namespace ModelAtlas.Core;
public record Cursor(string Circuit, string User, string Name, string Room, double X, double Y, DateTimeOffset Seen);
public sealed class Presence
{
    readonly Dictionary<string, Cursor> points = [];
    public event Action? Changed;
    public void Move(Cursor cursor)
    {
        lock (points)
            points[cursor.Circuit] = cursor;
        Changed?.Invoke();
    }

    public void Leave(string circuit)
    {
        lock (points)
            points.Remove(circuit);
        Changed?.Invoke();
    }

    public Cursor[] Others(string circuit, string room)
    {
        lock (points)
            return points.Values.Where(c => c.Circuit != circuit && c.Room == room && DateTimeOffset.UtcNow - c.Seen < TimeSpan.FromMinutes(1)).ToArray();
    }
}
