using System.Net.Mail;
using System.Text.Json;
using Microsoft.AspNetCore.Identity;

namespace ModelAtlas.Core;
public sealed partial class Repository : IDisposable
{
    readonly string file;
    readonly object gate = new();
    readonly FileStream lease;
    readonly Action<string, string> replaceFile;
    readonly ILogger<Repository> logger;
    private Database db;
    public event Action? Changed;
    // Accept the host logger while preserving direct repository construction for tools and disposable test stores.
    public Repository(string directory, IConfiguration? configuration = null, ILogger<Repository>? logger = null)
        : this(directory, configuration, (source, target) => File.Move(source, target, true), logger: logger) { }

    // Separate the atomic replacement and Git transport boundaries so failure recovery is testable on every OS.
    internal Repository(string directory, IConfiguration? configuration, Action<string, string> replaceFile,
        Func<string, IGitTransport>? createGit = null, ILogger<Repository>? logger = null)
    {
        this.replaceFile = replaceFile;
        this.logger = logger ?? Microsoft.Extensions.Logging.Abstractions.NullLogger<Repository>.Instance;
        this.createGit = createGit ?? (path => new GitTransport(path));
        // Only deployment-approved repositories may use the service account's Git credentials.
        allowedRemotes = Data.Parts(configuration?["GitRepositories"] ?? "");
        mainBranch = configuration?["GitMainBranch"] ?? "main";
        Directory.CreateDirectory(directory);
        lease = new FileStream(Path.Combine(directory, "writer.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        file = Path.Combine(directory, "workspace.json");
        db = File.Exists(file) ? JsonSerializer.Deserialize<Database>(File.ReadAllBytes(file), Data.Json) ?? throw new InvalidDataException("Invalid workspace.") : new();
        Data.Check(db.Format == 1, "Unknown storage format.");
    }

    public void Dispose() => lease.Dispose();
    public T Read<T>(Func<Database, T> read)
    {
        lock (gate)
            return read(db);
    }

    // Background jobs and API requests also produce portable changes on the published organization.
    public T Write<T>(Func<Database, T> write) => Transaction(next => {
        var result = write(next);
        CaptureServiceChanges(db, next);
        return result;
    });

    T Transaction<T>(Func<Database, T> write, bool notify = true)
    {
        T result;
        lock (gate)
        {
            var next = Data.Copy(db);
            result = write(next);
            var temp = file + "." + Data.Id() + ".tmp";
            try
            {
                using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    JsonSerializer.Serialize(stream, next, Data.Json);
                    stream.Flush(true);
                }

                replaceFile(temp, file);
                db = next;
            }
            finally
            {
                if (File.Exists(temp))
                    File.Delete(temp);
            }
        }

        if (notify) NotifyChanged("write");
        return result;
    }

    // A committed mutation must remain successful even if a UI subscriber or diagnostic sink fails afterward.
    // Isolate each callback so one stale/disposed subscriber cannot prevent other editors from refreshing.
    void NotifyChanged(string operation)
    {
        foreach (Action subscriber in Changed?.GetInvocationList() ?? [])
        {
            try { subscriber(); }
            catch (Exception error) when (error is not OutOfMemoryException)
            {
                try
                {
                    // Subscriber messages/stacks may contain secrets; record only safe operation and exception categories.
                    logger.LogWarning("Repository notification failed after {Operation} ({Type})", operation, error.GetType().Name);
                }
                catch (Exception loggingError) when (loggingError is not OutOfMemoryException)
                {
                    // Diagnostic providers are also outside the durable commit boundary and must not change its result.
                }
            }
        }
    }

    public static string Email(string input)
    {
        Data.Check(MailAddress.TryCreate(input, out var parsed) && parsed.Address.Equals(input, StringComparison.OrdinalIgnoreCase), "Enter a valid email address.");
        return input.Trim().ToLowerInvariant();
    }

    public string Register(string name, string email, string password, string orgName, string invitation = "")
    {
        email = Email(email);
        Data.Check(name.Trim().Length is> 0 and <= 100 && password.Length is >= 10 and <= 256, "Enter a name and a password of 10 to 256 characters.");
        return Write(db =>
        {
            Data.Check(!db.Users.Any(x => x.Email == email), "This account already exists.");
            var u = new Account
            {
                Name = name.Trim(),
                Email = email,
                Password = Data.Passwords.HashPassword(email, password)
            };
            db.Users.Add(u);
            if (invitation != "")
                Accept(db, u, invitation);
            else
                MakeOrg(db, u.Id, orgName);
            return u.Id;
        });
    }

    public string Login(string email, string password)
    {
        var user = Read(db => db.Users.FirstOrDefault(x => x.Email == email.Trim().ToLowerInvariant()));
        Data.Check(user != null && Data.Passwords.VerifyHashedPassword(user.Email, user.Password, password) != PasswordVerificationResult.Failed, "Email or password is incorrect.", 401);
        Write(db =>
        {
            foreach (var org in db.Organizations.Where(o => o.Seats.Any(s => s.User == user!.Id)))
                Log(org, user!.Id, "Signed in", "", "Account");
            return true;
        });
        return user!.Id;
    }

    public static Organization MakeOrg(Database db, string user, string name)
    {
        Data.Check(name.Trim().Length is> 0 and <= 120, "Enter an organization name.");
        var org = new Organization
        {
            Name = name.Trim(),
            Seats = [new()
            {
                User = user,
                Role = "Admin"
            }

            ],
            // Give the fictional commerce model a named owner that readers can find in its brief.
            Teams = [new Team { Id = "commerce-team", Name = "Commerce engineering" }],
            Landscapes = [Starter.Create(user)]
        };
        db.Organizations.Add(org);
        Log(org, user, "Created organization", "", "Account");
        return org;
    }

    public static void Accept(Database db, Account user, string token)
    {
        var hash = Data.Hash(token);
        var org = db.Organizations.FirstOrDefault(o => o.Invitations.Any(i => i.Hash == hash));
        Data.Check(org != null, "Invitation is invalid, revoked or already used.", 403);
        var invite = org!.Invitations.Single(i => i.Hash == hash);
        Data.Check(invite.Email == user.Email && invite.Expires > DateTimeOffset.UtcNow, "Invitation has expired or belongs to a different email.", 403);
        Administrative.CheckSeat(org, invite.Role, user.Id);
        org.Seats.RemoveAll(s => s.User == user.Id);
        org.Seats.Add(new() { User = user.Id, Role = invite.Role, Billing = invite.Billing, Landscapes = invite.Landscapes });
        org.Invitations.Remove(invite);
        org.Mail.RemoveAll(m => m.Email == user.Email);
        Log(org, user.Id, "Accepted invitation", "", "Account");
    }

    public static void Log(Organization org, string user, string action, string land, string source, string domain = "", ObjectEventRef[]? edits = null) => org.Audit.Add(new(DateTimeOffset.UtcNow, user, action, land, source, domain, edits));
    public static (Organization Org, Seat Seat, Landscape Land, Graph Graph) Resolve(Database db, Session s)
    {
        var org = db.Organizations.Find(s.Org);
        var seat = org.Seats.FirstOrDefault(x => x.User == s.User) ?? throw new Fault("Access denied.", 403);
        Data.Check(seat.Role == "Admin" || seat.Landscapes.Length == 0 || seat.Landscapes.Contains(s.Land), "Landscape access denied.", 403);
        var land = org.Landscapes.Find(s.Land);
        var graph = s.Version == "latest" ? land.Model : land.Drafts.FirstOrDefault(x => x.Id == s.Version)?.Model ?? land.Versions.Find(s.Version).Model;
        return (org, seat, land, graph);
    }

    public Outcome Execute(Session s, Command cmd, long? expected = null, string historyDiagram = "")
    {
        // Route edits through the login's private organization view, including its revision checks.
        return WriteSession(s, db => Apply(db, s, cmd, expected, historyDiagram));
    }

    internal static Outcome Apply(Database db, Session s, Command cmd, long? expected = null, string historyDiagram = "")
    {
        // All callers, including durable jobs and interactive commands, share the same validated boundary.
        cmd.Validate();
        var(org, seat, land, g) = Resolve(db, s);
        var draft = land.Drafts.FirstOrDefault(x => x.Id == s.Version);
        var admin = seat.Role == "Admin";
        var live = s.Version == "latest";
        Data.Check(live || draft?.Status == "In progress" || cmd.Action == "visit", "This version is read-only.", 403);
        Data.Check(seat.Role != "Viewer" || cmd.Action is "comment" or "reply" or "resolve" or "preferences" or "visit" or "join-request", "Editing access required.", 403);
        if (expected.HasValue)
            Data.Check(expected == (draft?.Revision ?? land.Revision), "This view changed. Refresh and retry.", 409);
        List<ObjectEventRef> edits = [];
        var result = Administrative.Apply(db, org, seat, land, g, s, cmd, edits);
        if (result == null)
        {
            var before = Data.Copy(g);
            var replay = cmd.Action is "undo-edit" or "redo-edit";
            if (replay)
                result = DiagramHistory.Replay(org, seat, land, g, s, cmd);
            else
            {
                if (historyDiagram != "") g.Diagrams.Find(historyDiagram);
                result = ModelCommands.Apply(org, seat, land, g, s, cmd);
                DiagramHistory.Record(land, s, historyDiagram, cmd, before, g);
            }
            // Apply structural validation to both ordinary edits and history replay.
            try { Rules.Validate(g); }
            catch (Fault error) when (replay && error.Code is 400 or 404)
            {
                throw new Fault("A model dependency changed since this edit. " + error.Message, 409);
            }
            if (draft != null)
            {
                draft.Revision++;
                draft.Edited = DateTimeOffset.UtcNow;
                if (!draft.Contributors.Contains(s.User))
                    draft.Contributors.Add(s.User);
            }
            else
                land.Revision++;
            if (replay || cmd.Action is "object" or "remove-object" or "batch-objects" or "duplicate-objects" or "diagram-from-source")
                ObjectActivity.Record(org, land, s, before, g, cmd.Action, edits);
            DiagramActivity.Record(land,s,before,g,cmd.Action is "move" or "move-selection" or "place" ? cmd.Required("diagram") : null);
            if (live)
                Events.Queue(org, land, before, g);
        }

        if (cmd.Action != "visit")
        {
            var objectCommand = cmd.Action is "object" or "remove-object" or "batch-objects" or "duplicate-objects";
            Log(org, s.User, cmd.Action + (cmd.V("name") != "" ? " · " + cmd.V("name") : ""), land.Id, s.Source, cmd.V("domain"),
                edits.Count > 0 || objectCommand ? edits.ToArray() : null);
        }
        return result;
    }
}

public static class Starter
{
    public static Landscape Create(string author)
    {
        var g = new Graph();
        g.Objects = [new()
        {
            Id = "customer",
            Name = "Customer",
            Type = "Actor",
            Summary = "Browses the catalog and places orders."
        }, new()
        {
            Id = "commerce",
            Name = "Commerce platform",
            // The starter uses normal ownership records so later edits are reflected in new briefs.
            Teams = ["commerce-team"],
            Summary = "Coordinates storefront, orders and fulfilment."
        }, new()
        {
            Id = "payments",
            Name = "Payment provider",
            External = true,
            Summary = "Authorizes customer payments."
        }, new()
        {
            Id = "web",
            Name = "Storefront",
            Type = "App",
            Parent = "commerce",
            Summary = "Web shopping experience."
        }, new()
        {
            Id = "orders",
            Name = "Order service",
            Teams = ["commerce-team"],
            Type = "App",
            Parent = "commerce",
            Summary = "Validates and records orders."
        }, new()
        {
            Id = "db",
            Name = "Orders database",
            Type = "Store",
            Parent = "commerce",
            Summary = "Stores orders and line items."
        }

        ];
        g.Connections = [new()
        {
            Id = "shop",
            Name = "Places an order",
            From = "customer",
            To = "commerce"
        }, new()
        {
            Id = "pay",
            Name = "Authorizes payment",
            From = "commerce",
            To = "payments"
        }, new()
        {
            Id = "submit",
            Name = "Submits order",
            From = "web",
            To = "orders"
        }, new()
        {
            Id = "save",
            Name = "Persists order",
            From = "orders",
            To = "db"
        }

        ];
        g.Diagrams = [new()
        {
            Id = "context",
            // Give newly seeded views the same explicit publication scope as a context created in the editor.
            Name = "Commerce context",
            Focus = "commerce",
            Pinned = true,
            Places = [new("customer", 45, 130), new("commerce", 300, 130, "apps"), new("payments", 555, 130)],
            Edges = ["shop", "pay"]
        }, new()
        {
            Id = "apps",
            Name = "Order processing",
            Level = "App",
            Parent = "commerce",
            Places = [new("web", 45, 145), new("orders", 305, 145), new("db", 565, 145)],
            Edges = ["submit", "save"]
        }

        ];
        g.Flows = [new()
        {
            Id = "checkout",
            Name = "Checkout",
            Diagram = "apps",
            Steps = [new()
            {
                Type = "Introduction",
                Name = "Checkout begins"
            }, new()
            {
                Type = "Message",
                Name = "Submit basket",
                Ref = "submit"
            }, new()
            {
                Type = "Message",
                Name = "Write order",
                Ref = "save"
            }, new()
            {
                Type = "Conclusion",
                Name = "Order recorded"
            }

            ]
        }

        ];
        // Explain an actual checkout write using the same editable decision and discussion records as user models.
        g.Decisions.Add(new Decision
        {
            Id = "order-persistence", Name = "Keep order writes in Order service", Status = "Approved",
            Context = "Checkout needs one place to validate an order before storing it.",
            Choice = "Order service owns the write to Orders database.",
            Consequences = "Storefront submits a basket through Order service. Changes to order storage stay behind that interface.",
            Related = ["orders", "save", "checkout"]
        });
        // Document the external obligation independently of the still-open choice of calling container.
        g.Decisions.Add(new Decision
        {
            Id = "payment-authorization", Name = "Delegate payment authorization", Status = "Approved",
            Context = "The commerce system needs an authorization outcome from outside its boundary.",
            Choice = "Use Payment provider to authorize customer payments.",
            Consequences = "Payment availability and authorization outcomes depend on an external service.",
            Related = ["commerce", "pay"]
        });
        return new()
        {
            Name = "Commerce landscape",
            Comments = [
                // Pair the unanswered implementation questions with the decisions that explain their context.
                new Discussion { Id = "payment-question", Author = author, Diagram = "context", Decision = "payment-authorization",
                    Name = "Which container calls the payment provider to authorize a payment?", X = 545, Y = 90 },
                new Discussion { Id = "order-retry-question", Author = author, Diagram = "apps", Decision = "order-persistence",
                    Name = "What should Storefront show if Order service cannot persist an order?", X = 350, Y = 95 }
            ],
            Model = g
        };
    }
}
