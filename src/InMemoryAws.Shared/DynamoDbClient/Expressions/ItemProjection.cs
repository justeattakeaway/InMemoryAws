namespace InMemoryAws.DynamoDb.Expressions;

/// <summary>
/// Applies a projection (a <c>ProjectionExpression</c>'s paths, or <c>AttributesToGet</c>) to an
/// item: the result holds only the projected values, nested as they are in the item. Projected
/// list elements keep their order and close up (<c>l[0], l[2]</c> gives a two-element list).
/// </summary>
internal static class ItemProjection
{
    public static Dictionary<string, DynamoValue> Apply(IReadOnlyDictionary<string, DynamoValue> item, IReadOnlyList<DocumentPath> paths)
    {
        var allTopLevel = true;
        for (var i = 0; i < paths.Count; i++)
        {
            if (!paths[i].IsTopLevel)
            {
                allTopLevel = false;
                break;
            }
        }

        if (allTopLevel)
        {
            var fast = new Dictionary<string, DynamoValue>(paths.Count, StringComparer.Ordinal);
            if (item is Dictionary<string, DynamoValue> dict)
            {
                for (var i = 0; i < paths.Count; i++)
                {
                    var name = paths[i].AttributeName;
                    if (dict.TryGetValue(name, out var value))
                    {
                        fast[name] = value;
                    }
                }
            }
            else
            {
                for (var i = 0; i < paths.Count; i++)
                {
                    var name = paths[i].AttributeName;
                    if (item.TryGetValue(name, out var value))
                    {
                        fast[name] = value;
                    }
                }
            }

            return fast;
        }

        var root = new Node();
        for (var i = 0; i < paths.Count; i++)
        {
            var path = paths[i];
            var value = path.Get(item);
            if (value is null)
            {
                continue;
            }

            var node = root;
            var steps = path.Steps;
            for (var j = 0; j < steps.Count; j++)
            {
                var step = steps[j];
                node = step.IsIndex ? node.Element(step.Index) : node.Child(step.Name!);
            }

            node.Value = value;
        }

        var result = new Dictionary<string, DynamoValue>(root.Children?.Count ?? 0, StringComparer.Ordinal);
        if (root.Children is not null)
        {
            foreach (var entry in root.Children)
            {
                result[entry.Key] = entry.Value.Build();
            }
        }

        return result;
    }

    /// <summary>Only the named top-level attributes of <paramref name="item"/>.</summary>
    public static Dictionary<string, DynamoValue> Attributes(IReadOnlyDictionary<string, DynamoValue> item, IReadOnlyList<string> names)
    {
        var result = new Dictionary<string, DynamoValue>(names.Count, StringComparer.Ordinal);
        if (item is Dictionary<string, DynamoValue> dict)
        {
            for (var i = 0; i < names.Count; i++)
            {
                var name = names[i];
                if (dict.TryGetValue(name, out var value))
                {
                    result[name] = value;
                }
            }
        }
        else
        {
            for (var i = 0; i < names.Count; i++)
            {
                var name = names[i];
                if (item.TryGetValue(name, out var value))
                {
                    result[name] = value;
                }
            }
        }

        return result;
    }

    private sealed class Node
    {
        public DynamoValue? Value { get; set; }

        public Dictionary<string, Node>? Children { get; private set; }

        public SortedDictionary<int, Node>? Elements { get; private set; }

        public Node Child(string name)
        {
            Children ??= new Dictionary<string, Node>(StringComparer.Ordinal);
            if (!Children.TryGetValue(name, out var child))
            {
                child = new Node();
                Children[name] = child;
            }

            return child;
        }

        public Node Element(int index)
        {
            Elements ??= [];
            if (!Elements.TryGetValue(index, out var element))
            {
                element = new Node();
                Elements[index] = element;
            }

            return element;
        }

        public DynamoValue Build()
        {
            if (Value is not null)
            {
                return Value;
            }

            if (Elements is not null)
            {
                var list = new List<DynamoValue>(Elements.Count);
                foreach (var element in Elements.Values)
                {
                    if (element.HasValue)
                    {
                        list.Add(element.Build());
                    }
                }

                return DynamoValue.FromList(list);
            }

            var map = new Dictionary<string, DynamoValue>(Children?.Count ?? 0, StringComparer.Ordinal);
            if (Children is not null)
            {
                foreach (var entry in Children)
                {
                    if (entry.Value.HasValue)
                    {
                        map[entry.Key] = entry.Value.Build();
                    }
                }
            }

            return DynamoValue.FromMap(map);
        }

        private bool HasValue
        {
            get
            {
                if (Value is not null)
                {
                    return true;
                }

                if (Children is not null)
                {
                    foreach (var c in Children.Values)
                    {
                        if (c.HasValue)
                        {
                            return true;
                        }
                    }
                }

                if (Elements is not null)
                {
                    foreach (var e in Elements.Values)
                    {
                        if (e.HasValue)
                        {
                            return true;
                        }
                    }
                }

                return false;
            }
        }
    }
}
