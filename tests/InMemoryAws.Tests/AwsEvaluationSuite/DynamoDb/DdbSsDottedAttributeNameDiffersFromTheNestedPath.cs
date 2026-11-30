// Translated from behavioral/dynamodb/check_ddb_ss_dotted_attribute_name_differs_from_the_nested_path.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SeededTable;
using static InMemoryAws.Tests.AwsEvaluationSuite.SsEstate;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.ddb-ss-dotted-attribute-name-differs-from-the-nested-path</summary>
[Category("AwsEvaluationSuite")]
public sealed class DdbSsDottedAttributeNameDiffersFromTheNestedPath
{
    private const string Check = "ddb-ss-dotted-attribute-name-differs-from-the-nested-path";

    private const string Dotted = "contact.email";

    /// <summary>
    /// A placeholder bound to <c>contact.email</c> names the top-level attribute with a dot; <c>#c.#e</c> names the email key inside a <c>contact</c> map.
    /// attribute_exists, attribute_type and ProjectionExpression must each resolve the two to different items.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.ddb-ss-dotted-attribute-name-differs-from-the-nested-path")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var flat = Rows.Where(r => r.Status == "active").ToDictionary(r => r.Id, r => Item((Dotted, S(r.Email))), StringComparer.Ordinal);
        var nested = Rows.Where(r => r.Status == "inactive").ToDictionary(r => r.Id, r => Item(("contact", M(("email", S(r.Email))))), StringComparer.Ordinal);
        var name = await Seed(ctx, Check, "dot", flat.Concat(nested).ToDictionary(kv => kv.Key, kv => kv.Value, StringComparer.Ordinal));
        List<string> wantFlat = [.. flat.Keys.Order(StringComparer.Ordinal)];
        List<string> wantNested = [.. nested.Keys.Order(StringComparer.Ordinal)];
        Ensure(
            (wantFlat.Count, wantNested.Count) == (2, 1),
            $"seed-derived expectations moved: {ListRepr(wantFlat)} {ListRepr(wantNested)}");
        var names = Names(("#d", Dotted), ("#c", "contact"), ("#e", "email"));

        async Task<List<string>> IdsOf(string expr, string[] used, Dictionary<string, AttributeValue>? vals) =>
            Ids((await ScanAll(ddb, name, r =>
            {
                r.FilterExpression = expr;
                r.ExpressionAttributeNames = used.ToDictionary(k => k, k => names[k], StringComparer.Ordinal);
                r.ExpressionAttributeValues = vals;
            })).Items);

        var cases = new (string Expr, string[] Used, Dictionary<string, AttributeValue>? Vals, List<string> Want)[]
        {
            ("attribute_exists(#d)", ["#d"], null, wantFlat),
            ("attribute_exists(#c.#e)", ["#c", "#e"], null, wantNested),
            ("attribute_type(#d, :t)", ["#d"], Item((":t", S("S"))), wantFlat),
            ("attribute_type(#c, :t)", ["#c"], Item((":t", S("M"))), wantNested),
        };
        foreach (var (expr, used, vals, want) in cases)
        {
            var got = await IdsOf(expr, used, vals);
            Ensure(got.SequenceEqual(want), $"{expr} with {Py.Repr(Dotted)} rows {ListRepr(wantFlat)} returned {ListRepr(got)}, expected {ListRepr(want)}");
        }

        Dictionary<string, AttributeValue> Key(string rid) => KeyOf(Rows.First(r => r.Id == rid));

        var top = (await ddb.GetItemAsync(new GetItemRequest
        {
            TableName = name,
            Key = Key(wantFlat[0]),
            ConsistentRead = true,
            ProjectionExpression = "#d",
            ExpressionAttributeNames = Names(("#d", Dotted)),
        })).Item;
        Ensure(Py.Equal(top, flat[wantFlat[0]]), $"projecting {Py.Repr(Dotted)} returned {Py.Repr(top)}, expected {Py.Repr(flat[wantFlat[0]])}");
        var path = (await ddb.GetItemAsync(new GetItemRequest
        {
            TableName = name,
            Key = Key(wantNested[0]),
            ConsistentRead = true,
            ProjectionExpression = "#c.#e",
            ExpressionAttributeNames = Names(("#c", "contact"), ("#e", "email")),
        })).Item;
        Ensure(
            Py.Equal(path, nested[wantNested[0]]),
            $"projecting the map path contact.email returned {Py.Repr(path)}, expected {Py.Repr(nested[wantNested[0]])}");
    }
}
