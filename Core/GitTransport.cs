using System.Diagnostics;
using System.Globalization;
using System.Text;

namespace ModelAtlas.Core;

// A private bare repository lets us read remote blobs as data. No checkout, filters or repository scripts run.
// Keep the blocking Git process boundary replaceable so concurrency and cancellation can be verified deterministically.
internal interface IGitTransport
{
    string? Fetch(string url, string branch, CancellationToken cancel = default);
    Dictionary<string, string> Read(string commit, CancellationToken cancel = default);
    string Commit(string localRef, string? parent, Dictionary<string, string> old, Dictionary<string, string> next, string message, CancellationToken cancel = default);
    void Push(string url, string commit, string branch, CancellationToken cancel = default);
    void StartBranch(string name, string commit);
    bool Contains(string ancestor, string head);
    string Squash(string origin, string publishedBase, string main, string session, string branch);
}
internal sealed class GitTransport : IGitTransport
{
    readonly string directory;
    readonly object gate = new();
    // Fetch updates only the upstream ref. Sharing its lock with fast-import would make local saves wait on the network
    // while holding the repository transaction lock, indirectly stalling every organization again.
    readonly object fetchGate = new();
    public GitTransport(string directory)
    {
        this.directory = directory;
        Directory.CreateDirectory(directory);
        Run("init", "--bare", "--quiet");
    }

    sealed record Result(int Code, byte[] Bytes)
    {
        public string Text => Encoding.UTF8.GetString(Bytes).TrimEnd('\r', '\n');
    }

    Result ProcessGit(string[] arguments, byte[]? input = null, CancellationToken cancel = default)
    {
        var info = new ProcessStartInfo("git") { WorkingDirectory = directory, UseShellExecute = false,
            RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true };
        foreach (var arg in new[] { "-c", "core.hooksPath=" + Path.Combine(directory, "disabled-hooks"),
            "-c", "gc.auto=0", "-c", "http.followRedirects=false", "-c", "protocol.ext.allow=never" }.Concat(arguments))
            info.ArgumentList.Add(arg);
        info.Environment["GIT_TERMINAL_PROMPT"] = "0";
        info.Environment["GCM_INTERACTIVE"] = "never";
        foreach (var who in new[] { "AUTHOR", "COMMITTER" })
        {
            info.Environment["GIT_" + who + "_NAME"] = "ModelAtlas";
            info.Environment["GIT_" + who + "_EMAIL"] = "service@modelatlas.invalid";
        }
        try
        {
            cancel.ThrowIfCancellationRequested();
            using var child = Process.Start(info)!;
            using var output = new MemoryStream();
            var drain = child.StandardOutput.BaseStream.CopyToAsync(output);
            var errors = child.StandardError.ReadToEndAsync();
            var feed = Task.Run(async () => {
                try { if (input != null) await child.StandardInput.BaseStream.WriteAsync(input); }
                catch (IOException) { /* Git may reject the request before reading stdin. */ }
                finally { child.StandardInput.Close(); }
            });
            // Kill and drain the process on timeout/cancellation so pipe tasks cannot outlive disposed streams.
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancel);
            deadline.CancelAfter(TimeSpan.FromSeconds(45));
            try { child.WaitForExitAsync(deadline.Token).GetAwaiter().GetResult(); }
            catch (OperationCanceledException)
            {
                if (!child.HasExited) child.Kill(true);
                child.WaitForExit();
                Task.WaitAll(feed, drain, errors);
                cancel.ThrowIfCancellationRequested();
                throw new Fault("Git timed out. Check repository access and connectivity.", 503);
            }
            Task.WaitAll(feed, drain, errors);
            // Git diagnostics can contain credential-helper output. Never expose them to the UI or log.
            return new(child.ExitCode, output.ToArray());
        }
        catch (System.ComponentModel.Win32Exception) { throw new Fault("The service could not start Git.", 503); }
    }

    string Checked(string[] args, byte[]? input = null, CancellationToken cancel = default)
    {
        var result = ProcessGit(args, input, cancel);
        Data.Check(result.Code == 0, "Git " + args[0] + " failed. Check repository access, branch permissions and connectivity.", 503);
        return result.Text;
    }
    string Run(params string[] args) => Checked(args);
    public string? Fetch(string url, string branch, CancellationToken cancel = default)
    {
        lock (fetchGate)
        {
            var name = "refs/heads/" + branch;
            var found = Checked(["ls-remote", "--refs", url, name], cancel: cancel);
            if (found.Length == 0) return null;
            Checked(["fetch", "--quiet", "--no-tags", url, "+" + name + ":refs/atlas/upstream"], cancel: cancel);
            return Checked(["rev-parse", "refs/atlas/upstream"], cancel: cancel);
        }
    }

    public Dictionary<string, string> Read(string commit, CancellationToken cancel = default)
    {
        var lines = Checked(["ls-tree", "-r", commit, "--", GitRecords.Root], cancel: cancel).Split('\n', StringSplitOptions.RemoveEmptyEntries);
        var objects = lines.Select(line => line.Split('\t', 2)).ToArray();
        Data.Check(objects.Length <= 200000 && objects.All(x => x.Length == 2 && x[0].StartsWith("100644 blob ")), "Invalid Git data tree.");
        var ids = objects.Select(x => x[0].Split(' ')[2]).ToArray();
        var input = Encoding.ASCII.GetBytes(string.Concat(ids.Select(id => id + "\n")));
        var batch = ProcessGit(["cat-file", "--batch"], input, cancel);
        Data.Check(batch.Code == 0, "Unable to read Git data.", 503);
        var files = new Dictionary<string, string>(StringComparer.Ordinal);
        int start = 0;
        foreach (var item in objects)
        {
            int end = Array.IndexOf(batch.Bytes, (byte)'\n', start);
            var header = Encoding.ASCII.GetString(batch.Bytes, start, end - start);
            int length = int.Parse(header.Split(' ')[2], CultureInfo.InvariantCulture);
            files.Add(item[1], Encoding.UTF8.GetString(batch.Bytes, end + 1, length));
            start = end + length + 2;
        }
        return files;
    }

    public void StartBranch(string name, string commit) => Run("update-ref", "refs/heads/" + name, commit);

    public string Commit(string localRef, string? parent, Dictionary<string, string> old, Dictionary<string, string> next, string message, CancellationToken cancel = default)
    {
        lock (gate)
        {
            // fast-import applies just this transaction's record changes and retains unrelated repository files.
            var stream = new StringBuilder();
            // The durable workspace head is the parent, including after an interrupted local transaction.
            stream.Append($"commit {localRef}\ncommitter ModelAtlas <service@modelatlas.invalid> {DateTimeOffset.UtcNow.ToUnixTimeSeconds()} +0000\ndata {Encoding.UTF8.GetByteCount(message)}\n{message}\n");
            if (parent != null) stream.Append($"from {parent}\n");
            foreach (var path in old.Keys.Except(next.Keys)) stream.Append($"D {path}\n");
            foreach (var (path, value) in next.Where(p => old.GetValueOrDefault(p.Key) != p.Value))
                stream.Append($"M 100644 inline {path}\ndata {Encoding.UTF8.GetByteCount(value)}\n{value}\n");
            stream.Append("\ndone\n");
            // Only the private cache ref may need rewinding after a failed workspace.json replacement.
            Checked(["fast-import", "--quiet", "--force", "--done"], Encoding.UTF8.GetBytes(stream.ToString()), cancel);
            return Checked(["rev-parse", localRef], cancel: cancel);
        }
    }

    public void Push(string url, string commit, string branch, CancellationToken cancel = default) =>
        Checked(["push", "--quiet", url, commit + ":refs/heads/" + branch], cancel: cancel);
    public bool Contains(string ancestor, string head) => ProcessGit(["merge-base", "--is-ancestor", ancestor, head]).Code == 0;

    public string Squash(string origin, string publishedBase, string main, string session, string branch)
    {
        // Git may line-merge two edits to one object. ModelAtlas requires manual resolution for that record.
        string[] Changed(string tip) => Run("diff", "--no-renames", "--name-only", origin, tip, "--", GitRecords.Root)
            .Split('\n', StringSplitOptions.RemoveEmptyEntries);
        Data.Check(Contains(publishedBase, main) && !Changed(main).Intersect(Changed(session)).Any(),
            "Both branches changed the same record, or main history was replaced.", 409);
        var result = ProcessGit(["merge-tree", "--write-tree", "--merge-base=" + origin, main, session]);
        Data.Check(result.Code != 1, "The session branch requires manual resolution.", 409);
        Data.Check(result.Code == 0, "Git could not compute the merge tree. Check the installed Git version.", 503);
        var tree = result.Text.Split('\n')[0];
        // One parent gives the merged tree ordinary squash-commit history.
        var sha = Run("commit-tree", tree, "-p", main, "-m", "Merge ModelAtlas session " + branch);
        Run("update-ref", "refs/atlas/merge/" + branch, sha);
        return sha;
    }
}
