namespace Erp.Core;

/// <summary>The BOM lines valid on one date, as a graph of any depth.</summary>
public sealed class Bom
{
    private readonly ILookup<int, BomLine> _children;

    public Bom(IEnumerable<BomLine> lines, DateOnly date)
    {
        _children = lines.Where(l => Validity.Covers(l.ValidFrom, l.ValidTo, date)).OrderBy(l => l.Id).ToLookup(l => l.ParentId);
    }

    public IEnumerable<BomLine> Components(int itemId) => _children[itemId];

    /// <summary>True if putting <paramref name="componentId"/> under <paramref name="parentId"/> would make an item contain itself.</summary>
    public bool WouldCreateCycle(int parentId, int componentId)
    {
        var seen = new HashSet<int>();
        var todo = new Stack<int>([componentId]);
        while (todo.TryPop(out var id))
        {
            if (id == parentId) return true;
            if (!seen.Add(id)) continue;
            foreach (var line in _children[id]) todo.Push(line.ComponentId);
        }
        return false;
    }

    /// <summary>Item ids ordered so that every parent comes before its components.</summary>
    public IReadOnlyList<int> ParentsFirst(IEnumerable<int> itemIds)
    {
        var done = new HashSet<int>();
        var result = new List<int>();
        void Visit(int id)
        {
            if (!done.Add(id)) return;
            foreach (var line in _children[id]) Visit(line.ComponentId);
            result.Add(id);
        }
        foreach (var id in itemIds) Visit(id);
        result.Reverse();
        return result;
    }
}
