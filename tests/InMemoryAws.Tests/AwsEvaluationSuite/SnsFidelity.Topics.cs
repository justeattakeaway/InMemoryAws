using System.Text;
using System.Text.Json.Nodes;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite;

/// <summary>The topic-policy size checks' shared builder.</summary>
public static partial class SnsFidelity
{
    /// <summary>
    /// A compact one-statement Deny policy for Principal <c>*</c> of exactly <paramref name="size"/>
    /// UTF-8 bytes (<c>json.dumps(doc, separators=(",", ":"))</c>): the bulk is a list of
    /// <c>aws:PrincipalTag/<paramref name="tagKey"/></c> values, each <paramref name="pad"/> characters
    /// of <paramref name="fill"/>, the last one stretched to the exact size. <paramref name="id"/>, when
    /// given, is the document's <c>Id</c>.
    /// </summary>
    public static string SizedDenyPolicy(
        string topicArn, int size, string sid, string action, string tagKey, char fill, int pad, string? id = null)
    {
        var values = new List<string>();

        string Text()
        {
            var doc = new JsonObject { ["Version"] = "2012-10-17" };
            if (id is not null)
            {
                doc["Id"] = id;
            }

            doc["Statement"] = new JsonArray(new JsonObject
            {
                ["Sid"] = sid,
                ["Effect"] = "Deny",
                ["Principal"] = new JsonObject { ["AWS"] = "*" },
                ["Action"] = action,
                ["Resource"] = topicArn,
                ["Condition"] = new JsonObject
                {
                    ["StringEquals"] = new JsonObject
                    {
                        [$"aws:PrincipalTag/{tagKey}"] = new JsonArray(values.Select(v => (JsonNode?)v).ToArray()),
                    },
                },
            });
            return doc.ToJsonString();
        }

        int Length() => Encoding.UTF8.GetByteCount(Text());

        while (size - Length() >= 2 * pad)
        {
            values.Add(new string(fill, pad));
        }

        values[^1] += new string(fill, size - Length());
        var text = Text();
        Ensure(Encoding.UTF8.GetByteCount(text) == size, $"padding built {Encoding.UTF8.GetByteCount(text)} bytes, wanted {size}");
        return text;
    }
}
