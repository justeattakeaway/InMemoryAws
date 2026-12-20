namespace InMemoryAws;

/// <summary>
/// <c>equals-ignore-case</c> as Event Ruler matches it: each code point of the operand stands for
/// itself, its lower-case form or its upper-case form (Java's <c>toLowerCase</c>/<c>toUpperCase</c>
/// in the root locale, full mappings included), and the value must spell one choice per code point.
/// So <c>ß</c> is matched by <c>ß</c> or <c>SS</c> but never <c>ss</c>, and a value is never
/// normalised: a decomposed accent or the capital sharp s is a different code point.
/// </summary>
internal static class EventRulerCaseForms
{
    /// <summary>The full (length-changing) mappings of Unicode's SpecialCasing.txt that Java applies in the root locale.</summary>
    private static readonly Dictionary<string, string> SpecialUpper = new(StringComparer.Ordinal)
    {
        ["\u00df"] = "SS", // ß
        ["\u0149"] = "\u02bcN", // ŉ
        ["\u01f0"] = "J\u030c", // ǰ
        ["\u0390"] = "\u0399\u0308\u0301", // ΐ
        ["\u03b0"] = "\u03a5\u0308\u0301", // ΰ
        ["\u0587"] = "\u0535\u0552", // և
        ["\u1e96"] = "H\u0331",
        ["\u1e97"] = "T\u0308",
        ["\u1e98"] = "W\u030a",
        ["\u1e99"] = "Y\u030a",
        ["\u1e9a"] = "A\u02be",
        ["\ufb00"] = "FF",
        ["\ufb01"] = "FI",
        ["\ufb02"] = "FL",
        ["\ufb03"] = "FFI",
        ["\ufb04"] = "FFL",
        ["\ufb05"] = "ST",
        ["\ufb06"] = "ST",
    };

    private static readonly Dictionary<string, string> SpecialLower = new(StringComparer.Ordinal)
    {
        ["\u0130"] = "i\u0307", // İ
    };

    /// <summary>Whether <paramref name="value"/> equals <paramref name="operand"/> ignoring case.</summary>
    public static bool AreEqual(string value, string operand) => Ends(value, 0, Forms(operand), 0).Contains(value.Length);

    /// <summary>Whether <paramref name="value"/> starts with <paramref name="operand"/> ignoring case.</summary>
    public static bool StartsWith(string value, string operand) => Ends(value, 0, Forms(operand), 0).Count > 0;

    /// <summary>Whether <paramref name="value"/> ends with <paramref name="operand"/> ignoring case.</summary>
    public static bool EndsWith(string value, string operand)
    {
        var forms = Forms(operand);
        for (var start = value.Length; start >= 0; start--)
        {
            if (Ends(value, start, forms, 0).Contains(value.Length))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Every position in <paramref name="value"/> where the forms from <paramref name="index"/> on, spelled from <paramref name="at"/>, can end.</summary>
    private static HashSet<int> Ends(string value, int at, List<string[]> forms, int index)
    {
        var positions = new HashSet<int> { at };
        for (var i = index; i < forms.Count && positions.Count > 0; i++)
        {
            var next = new HashSet<int>();
            foreach (var p in positions)
            {
                foreach (var form in forms[i])
                {
                    if (p + form.Length <= value.Length && string.CompareOrdinal(value, p, form, 0, form.Length) == 0)
                    {
                        next.Add(p + form.Length);
                    }
                }
            }

            positions = next;
        }

        return positions;
    }

    /// <summary>The spellings each code point of <paramref name="operand"/> stands for.</summary>
    private static List<string[]> Forms(string operand)
    {
        var forms = new List<string[]>();
        for (var i = 0; i < operand.Length; i += char.IsSurrogatePair(operand, i) ? 2 : 1)
        {
            var c = char.IsSurrogatePair(operand, i) ? operand.Substring(i, 2) : operand.Substring(i, 1);
#pragma warning disable CA1308 // Java's toLowerCase is one of the forms a letter stands for.
            var lower = SpecialLower.TryGetValue(c, out var l) ? l : c.ToLowerInvariant();
#pragma warning restore CA1308
            var upper = SpecialUpper.TryGetValue(c, out var u) ? u : c.ToUpperInvariant();
            forms.Add(new[] { c, lower, upper }.Distinct(StringComparer.Ordinal).ToArray());
        }

        return forms;
    }
}
