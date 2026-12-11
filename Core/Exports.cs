using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Xml.Linq;
using SkiaSharp;

namespace ModelAtlas.Core;
public record Download(byte[] Bytes, string Type, string Name);
public static class Exports
{
    static string CsvField(string s) => "\"" + s.Replace("\"", "\"\"") + "\"";
    public static string Csv(IEnumerable<string[]> rows) => string.Join("\r\n", rows.Select(r => string.Join(',', r.Select(CsvField))));
    public static Graph Scope(Graph g, string scope)
    {
        if (scope == "" || scope == "landscape")
            return g;
        var d = g.Diagrams.FirstOrDefault(x => x.Id == scope);
        var ids = d != null ? d.Places.Select(p => p.Object).ToHashSet() : g.Objects.Where(o => o.Domain == scope || g.Below(o.Id, scope)).Select(o => o.Id).ToHashSet();
        Data.Check(d != null || g.Domains.Any(x => x.Id == scope) || g.Objects.Any(x => x.Id == scope), "Unknown export scope.", 404);
        var views = g.Diagrams.Where(v => d != null ? v.Id == scope : v.Domain == scope || ids.Contains(v.Parent)).ToList();
        var connections = g.Connections.Where(e => d != null ? d.Edges.Contains(e.Id) : ids.Contains(e.From) && ids.Contains(e.To)).ToList();
        var taxonomy = g.Objects.Where(o=>ids.Contains(o.Id)).SelectMany(o=>o.Tags.Concat(o.Tech))
            .Concat(connections.SelectMany(e=>e.Tags.Concat(e.Tech))).ToHashSet();
        return new()
        {
            Domains = g.Domains.Where(x => x.Id == scope || g.Objects.Any(o => ids.Contains(o.Id) && o.Domain == x.Id)).ToList(),
            Objects = g.Objects.Where(o => ids.Contains(o.Id)).ToList(),
            Connections = connections,
            Diagrams = views,
            DiagramGroups = g.DiagramGroups.Where(group=>views.Any(v=>v.GroupId==group.Id)).ToList(),
            Flows = g.Flows.Where(f => views.Any(v => v.Id == f.Diagram)).ToList(),
            Taxonomy = g.Taxonomy.Where(t => taxonomy.Contains(t.Id)).ToList()
        };
    }

    public static Download File(Graph full, string format, string scope, string orientation = "Portrait", IEnumerable<Team>? teams = null)
    {
        var g = Scope(full, scope);
        string title = scope == "landscape" || scope == "" ? "Architecture landscape" : full.Label(scope);
        var lines = new List<string>
        {
            "# " + title,
            "",
            "## Model objects"
        };
        foreach (var o in g.Objects)
        {
            lines.Add($"- {o.Name} [{o.Type}, {o.Status}] {o.Summary}");
            if (o.Description != "")
                lines.Add("  " + o.Description);
        }

        lines.Add("## Connections");
        foreach (var e in g.Connections)
            lines.Add($"- {full.Label(e.From)} → {full.Label(e.To)}: {e.Name}");
        lines.Add("## Flows");
        foreach (var f in g.Flows)
        {
            lines.Add("### " + f.Name);
            lines.AddRange(f.Steps.Select((s, i) => $"{i + 1}. {s.Name}"));
        }

        lines.Add("## Tags and technologies");
        lines.AddRange(g.Taxonomy.Select(t => "- " + t.Name));
        lines.Add("## Ownership teams");
        lines.AddRange((teams ?? []).Where(t => scope is "" or "landscape" || g.Objects.Any(o => o.Teams.Contains(t.Id))).Select(t => "- " + t.Name));
        string md = string.Join('\n', lines);
        Download Text(string body, string type, string ext) => new(Encoding.UTF8.GetBytes(body), type, "architecture." + ext);
        switch (format)
        {
            case "json":
                return Text(JsonSerializer.Serialize(new { g.Domains, g.Objects, g.Connections, g.Flows, g.Diagrams, g.DiagramGroups, g.Taxonomy, TagGroups = g.TagGroups.Cast<Item>().Concat(g.Taxonomy.Where(t => t.Kind == "Tag" && t.Group != "").Select(t => new Item { Id = t.Group, Name = t.Group })).DistinctBy(x => x.Name), Tags = g.Taxonomy.Where(t => t.Kind == "Tag"), g.Decisions, Teams = (teams ?? []).Where(t => scope is "" or "landscape" || g.Objects.Any(o => o.Teams.Contains(t.Id))).Select(t => new { t.Id, t.Name }) }, Data.Json), "application/json", "json");
            case "objects.csv":
                return Text(Csv(new[] { new[] { "Id", "Name", "Type", "Parent", "Domain", "Status", "Description" } }.Concat(g.Objects.Select(x => new[] { x.Id, x.Name, x.Type, x.Parent, x.Domain, x.Status, x.Summary }))), "text/csv", "objects.csv");
            case "connections.csv":
                return Text(Csv(new[] { new[] { "Id", "Name", "Sender", "Receiver", "Direction", "Via", "Status" } }.Concat(g.Connections.Select(x => new[] { x.Id, x.Name, full.Label(x.From), full.Label(x.To), x.Direction, x.Via, x.Status }))), "text/csv", "connections.csv");
            case "md":
            case "llms.txt":
                return Text(md, "text/plain", format);
            case "html":
                return Text("<!doctype html><meta charset=utf-8><title>" + WebUtility.HtmlEncode(title) + "</title>" + string.Concat(lines.Select(l =>
                {
                    var tag = l.StartsWith("### ") ? "h3" : l.StartsWith("## ") ? "h2" : l.StartsWith("# ") ? "h1" : "p";
                    return $"<{tag}>{WebUtility.HtmlEncode(l.TrimStart('#', ' '))}</{tag}>";
                })), "text/html", "html");
            case "pdf":
                return new(Pdf(lines, orientation == "Landscape"), "application/pdf", "architecture.pdf");
            case "svg":
            case "png":
                var d = full.Diagrams.Find(scope);
                return format == "svg" ? Text(Svg(full, d), "image/svg+xml", "svg") : new(Png(full, d), "image/png", "diagram.png");
            default:
                throw new Fault("Unknown export format.");
        }
    }

    public static string Sequence(Graph g, Flow f, string format)
    {
        var lines = new List<string>();
        if (format == "mermaid")
            lines.Add("sequenceDiagram");
        else if (format == "plantuml")
            lines.Add("@startuml");
        string Alias(string s) => "p" + Data.Hash(s)[..9];
        string Safe(string s) => s.Replace("\r", " ").Replace("\n", " ").Replace(";", " ").Replace("\"", "'");
        var ids = new HashSet<string>();
        foreach (var step in f.Steps)
        {
            if (step.Type == "Process")
                ids.Add(step.Ref);
            if (step.Type == "Message")
            {
                var e = g.Connections.Find(step.Ref);
                ids.Add(e.From);
                ids.Add(e.To);
            }
        }

        if (format != "text")
            foreach (var id in ids)
                lines.Add(format == "mermaid" ? $"participant {Alias(id)} as {Safe(g.Label(id))}" : $"participant \"{Safe(g.Label(id))}\" as {Alias(id)}");
        foreach (var st in f.Steps)
        {
            if (st.Type == "Message")
            {
                var e = g.Connections.Find(st.Ref);
                var(a, b) = st.Reverse ? (e.To, e.From) : (e.From, e.To);
                lines.Add(format == "text" ? $"{g.Label(a)} → {g.Label(b)}: {st.Name}" : $"{Alias(a)}{(format == "mermaid" ? "->>" : " -> ")}{Alias(b)}: {Safe(st.Name)}");
            }
            else if (st.Type == "Process")
                lines.Add(format == "text" ? st.Name : $"{Alias(st.Ref)}{(format == "mermaid" ? "->>" : " -> ")}{Alias(st.Ref)}: {Safe(st.Name)}");
            else
                lines.Add((format == "mermaid" ? "%% " : format == "plantuml" ? "' " : "") + st.Type + ": " + Safe(st.Name));
        }

        if (format == "plantuml")
            lines.Add("@enduml");
        return string.Join('\n', lines);
    }

    public static string Coordinate(double value) => value.ToString(System.Globalization.CultureInfo.InvariantCulture);

    public readonly record struct DiagramBounds(float X, float Y, float W, float H)
    {
        public string ViewBox => FormattableString.Invariant($"{X} {Y} {W} {H}");
    }

    public static DiagramBounds Bounds(Diagram d, IReadOnlyList<DrawnEdge>? edges = null) => Bounds(d.Places,edges);

    public static DiagramBounds Bounds(IReadOnlyList<Place> places, IReadOnlyList<DrawnEdge>? edges)
    {
        if (places.Count == 0) return new(0, 0, 820, 350);
        var left = places.Min(p => p.X) - 36;
        var right = places.Max(p => p.X) + 216;
        var top = places.Min(p => p.Y) - 48;
        var bottom = places.Max(p => p.Y) + 105;
        foreach (var e in edges ?? [])
        {
            left=Math.Min(left,Math.Min(e.LabelX-99,e.OuterX-8)); right=Math.Max(right,Math.Max(e.LabelX+99,e.OuterX+8));
            top=Math.Min(top,Math.Min(e.LabelY-15,e.OuterY-8)); bottom=Math.Max(bottom,Math.Max(e.LabelY+6,e.OuterY+8));
        }
        var width = Math.Max(450, right - left);
        var height = Math.Max(215, bottom - top);
        return new((float)((left+right-width)/2), (float)((top+bottom-height)/2), (float)width, (float)height);
    }

    public static string Svg(Graph g, Diagram d) => DiagramSvg(g, d).ToString();

    // Both the standalone image and an offline brief use the same authored geometry and direction markers.
    // A diagram-specific marker ID allows several inline SVGs to coexist in a single HTML document.
    internal static XElement DiagramSvg(Graph g, Diagram d, Element? focus = null)
    {
        XNamespace ns = "http://www.w3.org/2000/svg";
        var lines = DiagramDrawing.Edges(g,d);
        var bounds = Bounds(d,lines);
        var (_, _, w, h) = bounds;
        var root = new XElement(ns + "svg", new XAttribute("viewBox", bounds.ViewBox), new XAttribute("width", w), new XAttribute("height", h));
        var title = focus == null ? d.Name : $"{(d.Level == "Context" ? "System context" : "Container")} diagram for {focus.Name} — {d.Name}";
        // Put the scope and key inside the artwork so copying or printing a figure preserves its notation.
        if (focus != null)
        {
            var framed = new DiagramBounds(bounds.X, bounds.Y - 32, Math.Max(520, w), h + 82);
            root.SetAttributeValue("viewBox", framed.ViewBox);
            root.SetAttributeValue("width", framed.W);
            root.SetAttributeValue("height", framed.H);
            XElement Caption(float y, int size, string value) => new(ns + "text", new XAttribute("x", framed.X + 8),
                new XAttribute("y", y), new XAttribute("font-size", size), value);
            root.Add(Caption(framed.Y + 24, 16, DiagramDrawing.Caption(title, (int)(framed.W / 10))),
                Caption(bounds.Y + h + 14, 11, "Key · Solid border = inside this system. Dashed border = outside."),
                Caption(bounds.Y + h + 32, 11, "Arrowheads show direction. Two heads = bidirectional. Plain line = undirected."));
        }
        var marker = "arrow-" + Data.Hash(d.Id);
        root.Add(new XAttribute("role", "img"), new XAttribute("aria-label", title), new XElement(ns + "title", title),
            new XElement(ns + "defs", new XElement(ns + "marker", new XAttribute("id", marker), new XAttribute("viewBox", "0 0 10 10"),
                new XAttribute("refX", 10), new XAttribute("refY", 5), new XAttribute("markerWidth", 8), new XAttribute("markerHeight", 8),
                new XAttribute("orient", "auto-start-reverse"), new XElement(ns + "polygon", new XAttribute("points", "0,0 10,5 0,10"), new XAttribute("fill", "#395d70")))));
        foreach (var line in lines)
        {
            root.Add(new XElement(ns + "path", new XAttribute("d",line.Path), new XAttribute("fill","none"), new XAttribute("stroke","#395d70"),
                line.Edge.Direction == "Undirected" ? null : new XAttribute("marker-end", $"url(#{marker})"),
                line.Edge.Direction == "Bidirectional" ? new XAttribute("marker-start", $"url(#{marker})") : null, new XElement(ns+"title",line.Edge.Name)),
                new XElement(ns + "text", new XAttribute("x",line.LabelX), new XAttribute("y",line.LabelY), new XAttribute("text-anchor","middle"), new XAttribute("font-size",11), DiagramDrawing.Caption(line.Edge.Name,25)));
        }

        foreach (var p in d.Places)
        {
            var o = g.Objects.Find(p.Object);
            // Textual types and dashed boundaries retain their meaning when printed in grayscale.
            var outside = focus != null && !g.Below(o.Id, focus.Id);
            root.Add(new XElement(ns + "rect", new XAttribute("x", p.X), new XAttribute("y", p.Y), new XAttribute("width", 180), new XAttribute("height", 66), new XAttribute("rx", 10), new XAttribute("fill", outside ? "#f5f5f5" : "#e4f0f3"), new XAttribute("stroke", "#598496"), outside ? new XAttribute("stroke-dasharray", "5 3") : null),
                new XElement(ns + "text", new XAttribute("x", p.X + 10), new XAttribute("y", p.Y + (focus == null ? 24 : 18)), new XElement(ns+"title",o.Name), DiagramDrawing.Caption(o.Name,23)),
                new XElement(ns + "text", new XAttribute("x", p.X + 10), new XAttribute("y", p.Y + (focus == null ? 48 : 34)), new XAttribute("font-size", 12), focus == null ? o.Type : SystemBrief.C4Type(o)));
            // Wrap a short responsibility at a word boundary so the commerce example is legible on paper without hovering.
            if (focus != null && o.Summary != "")
            {
                var summary = o.Summary.Trim();
                var split = summary.Length > 30 ? summary.LastIndexOf(' ', 30) : -1;
                var rows = split > 0 ? new[] { summary[..split], summary[(split + 1)..] } : new[] { summary };
                for (int i = 0; i < rows.Length; i++)
                    root.Add(new XElement(ns + "text", new XAttribute("x", p.X + 10), new XAttribute("y", p.Y + 48 + i * 12),
                        new XAttribute("font-size", 10), new XElement(ns + "title", o.Summary), DiagramDrawing.Caption(rows[i], 32)));
            }
        }

        return root;
    }

    static byte[] Png(Graph g, Diagram d)
    {
        var lines = DiagramDrawing.Edges(g,d);
        var bounds = Bounds(d,lines);
        var (_, _, w, h) = bounds;
        Data.Check(w * h <= 16000000, "Diagram is too large for raster export.");
        using var surface = SKSurface.Create(new SKImageInfo((int)w, (int)h));
        var cv = surface.Canvas;
        cv.Clear(SKColors.White);
        cv.Translate(-bounds.X, -bounds.Y);
        using var pen = new SKPaint
        {
            IsAntialias = true
        };
        using var font = new SKFont(SKTypeface.Default, 15);
        foreach (var line in lines)
        {
            using var path = SKPath.ParseSvgPathData(line.Path);
            pen.Color = SKColors.SlateGray;
            pen.Style = SKPaintStyle.Stroke;
            cv.DrawPath(path,pen);
            pen.Style = SKPaintStyle.Fill;
            cv.DrawText(DiagramDrawing.Caption(line.Edge.Name,25),(float)line.LabelX,(float)line.LabelY,SKTextAlign.Center,font,pen);
        }

        foreach (var p in d.Places)
        {
            pen.Color = SKColor.Parse("#deedf1");
            cv.DrawRoundRect((float)p.X, (float)p.Y, 180, 66, 8, 8, pen);
            pen.Color = SKColors.Black;
            var o = g.Objects.Find(p.Object);
            cv.DrawText(DiagramDrawing.Caption(o.Name,23), (float)p.X + 10, (float)p.Y + 25, SKTextAlign.Left, font, pen);
            cv.DrawText(o.Type, (float)p.X + 10, (float)p.Y + 48, SKTextAlign.Left, font, pen);
        }

        using var image = surface.Snapshot();
        using var bytes = image.Encode(SKEncodedImageFormat.Png, 100);
        return bytes.ToArray();
    }

    static byte[] Pdf(List<string> lines, bool landscape)
    {
        using var stream = new MemoryStream();
        using var doc = SKDocument.CreatePdf(stream);
        float w = landscape ? 792 : 612, h = landscape ? 612 : 792;
        var cv = doc.BeginPage(w, h);
        using var font = new SKFont(SKTypeface.Default, 11);
        using var pen = new SKPaint
        {
            Color = SKColors.Black,
            IsAntialias = true
        };
        float y = 40;
        foreach (var line in lines)
        {
            var words = line.Split(' ');
            string carry = "";
            foreach (var word in words)
            {
                if (carry.Length > 0 && font.MeasureText(carry + " " + word) > w - 75)
                {
                    Print(carry);
                    carry = "";
                }

                carry += (carry.Length == 0 ? "" : " ") + word;
            }

            Print(carry);
        }

        void Print(string text)
        {
            if (y > h - 35)
            {
                doc.EndPage();
                cv = doc.BeginPage(w, h);
                y = 40;
            }

            cv.DrawText(text, 36, y, SKTextAlign.Left, font, pen);
            y += 16;
        }

        doc.EndPage();
        doc.Close();
        return stream.ToArray();
    }
}
