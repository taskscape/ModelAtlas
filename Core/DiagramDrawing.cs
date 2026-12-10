using System.Globalization;

namespace ModelAtlas.Core;

public record DrawnEdge(Edge Edge, string Path, double LabelX, double LabelY, double FromX, double FromY, double ToX, double ToY, double OuterX, double OuterY, string VisibleFrom, string VisibleTo);

public static class DiagramDrawing
{
    // One geometry calculation serves the interactive canvas and both image exports.
    public static List<DrawnEdge> Edges(Graph graph, Diagram diagram)
    {
        var placements = diagram.Places.ToDictionary(p => p.Object);
        var objects = graph.Objects.ToDictionary(o => o.Id);
        var edges = graph.Connections.ToDictionary(e => e.Id);
        Place? Endpoint(string id)
        {
            for (int i = 0; i < 3; i++)
            {
                if (placements.TryGetValue(id, out var p)) return p;
                if (!objects.TryGetValue(id, out var o) || o.Parent == "") break;
                id = o.Parent;
            }
            return null;
        }
        var visible = (from id in diagram.Edges let e = edges.GetValueOrDefault(id) where e != null
            let a = Endpoint(e.From) let b = Endpoint(e.To) where a != null && b != null select (e,a,b)).ToArray();
        var result = new List<DrawnEdge>(visible.Length);
        foreach (var group in visible.GroupBy(r => string.CompareOrdinal(r.a.Object,r.b.Object)<=0 ? (r.a.Object,r.b.Object) : (r.b.Object,r.a.Object)))
        {
            var members = group.ToArray();
            for (int i=0; i<members.Length; i++)
            {
                var (e,a,b) = members[i];
                var t = e.LabelPosition switch { "Start" => .26, "End" => .74, _ => .5 };
                if (a.Object == b.Object)
                {
                    var x = a.X+60; var y = a.Y; var h = 44+i*22; var end = a.X+130;
                    result.Add(new(e, FormattableString.Invariant($"M{x} {y} C{x-35} {y-h} {end+35} {y-h} {end} {y}"),
                        x+(end-x)*t, y-.75*h-5, x,y-9,end,y-9,end+35,y-h,a.Object,b.Object));
                    continue;
                }
                var lane = (i - (members.Length-1)/2d)*24;
                var vertical = Math.Abs(b.Y-a.Y)*180 > Math.Abs(b.X-a.X)*66;
                double x1=a.X+90, y1=a.Y+33, x2=b.X+90, y2=b.Y+33;
                var sign = vertical ? Math.Sign(y2-y1) : (x2>=x1 ? 1 : -1);
                if (vertical) { y1 += sign*33; y2 -= sign*33; }
                else { x1 += sign*90; x2 -= sign*90; }
                var mx=(x1+x2)/2; var my=(y1+y2)/2;
                var bend=lane+(e.Shape=="Curved" && members.Length==1 ? -24 : 0);
                var cx=mx+(vertical?bend:0); var cy=my+(vertical?0:bend);
                FormattableString path;
                double lx=x1+(x2-x1)*t, ly=y1+(y2-y1)*t;
                if(e.Shape=="Square")
                {
                    // Distinct parallel orthogonal routes also need a distinct middle segment.
                    if(!vertical) path=$"M{x1} {y1} H{x1+(x2-x1)*.25} V{cy} H{x1+(x2-x1)*.75} V{y2} H{x2}";
                    else path=$"M{x1} {y1} V{y1+(y2-y1)*.25} H{cx} V{y1+(y2-y1)*.75} H{x2} V{y2}";
                    if(vertical) lx=cx; else ly=cy;
                }
                else if (bend != 0 || e.Shape=="Curved")
                {
                    path=$"M{x1} {y1} Q{2*cx-mx} {2*cy-my} {x2} {y2}";
                    lx+=4*t*(1-t)*(cx-mx); ly+=4*t*(1-t)*(cy-my);
                }
                else path=$"M{x1} {y1} L{x2} {y2}";
                var handleX = vertical ? 0 : sign*9;
                var handleY = vertical ? sign*9 : 0;
                result.Add(new(e,FormattableString.Invariant(path),lx,ly-6,x1+handleX,y1+handleY,x2-handleX,y2-handleY,cx,cy,a.Object,b.Object));
            }
        }
        ArrangeLabels(result, diagram.Places, graph);
        return result;
    }

    static void ArrangeLabels(List<DrawnEdge> lines, List<Place> nodes, Graph graph)
    {
        var occupied = nodes.Select(p => (Left:p.X-4, Top:p.Y-16, Right:p.X+184, Bottom:p.Y+70)).ToList();
        for (int i = 0; i < lines.Count; i++)
        {
            var line = lines[i];
            var edge = line.Edge;
            var caption = Caption(edge.Name + (edge.Via=="" ? "" : " · "+graph.Label(edge.Via)),25);
            var halfWidth = Math.Min(25, StringInfo.ParseCombiningCharacters(caption).Length)*3.8+4;
            double x = line.LabelX, y = line.LabelY;
            bool IsFree(double baseline) => !occupied.Any(r => x+halfWidth>r.Left && x-halfWidth<r.Right &&
                baseline+3>r.Top && baseline-12<r.Bottom);
            if (!IsFree(y))
            {
                for (int row = 1; row <= 10; row++)
                {
                    if (IsFree(line.LabelY-row*18)) { y=line.LabelY-row*18; break; }
                    if (IsFree(line.LabelY+row*18)) { y=line.LabelY+row*18; break; }
                }
            }
            occupied.Add((x-halfWidth,y-12,x+halfWidth,y+3));
            lines[i] = line with { LabelY=y };
        }
    }

    public static string Caption(string name, int count)
    {
        if (name.Length <= count) return name;
        var indices = StringInfo.ParseCombiningCharacters(name);
        return indices.Length <= count ? name : name[..indices[count-1]]+"…";
    }
}
