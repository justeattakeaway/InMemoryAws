// Translated from behavioral/dynamodb/check_ddb_frc_empty_string_gsi_key_on_put_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.FrcEstate;
using static InMemoryAws.Tests.AwsEvaluationSuite.SeededTable;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.ddb-frc-empty-string-gsi-key-on-put-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class DdbFrcEmptyStringGsiKeyOnPutRejected
{
    private const string Check = "ddb-frc-empty-string-gsi-key-on-put-rejected";

    private const string IndexExpected =
        "One or more parameter values are not valid. A value specified for a secondary index key is " +
        "not supported. The AttributeValue for a key attribute cannot contain an empty string value. " +
        "IndexName: by-tag, IndexKey: tag";

    /// <summary>
    /// A GSI is read eventually consistent only: a write reaches it "within a fraction of a second, under
    /// normal conditions" (DynamoDB GSI docs), so the index is re-queried every 1 s for up to this long.
    /// </summary>
    private const double IndexPropagationCapS = 30.0;

    /// <summary>
    /// PutItem of an item whose GSI key is an empty string is refused ValidationException with the
    /// exact message, lands in neither the base table nor the (eventually consistent) index, and the
    /// identical id then succeeds once the key attribute is non-empty.
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/HowItWorks.NamingRulesDataTypes.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.ddb-frc-empty-string-gsi-key-on-put-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var name = await MakeTable(ctx, Check, "gsi", gsiOnTag: true);
        await ddb.PutItemAsync(name, SeedItems()[2]);
        var got = await Error(() => ddb.PutItemAsync(name, SeedItems()[0]));
        Ensure(
            got == ("ValidationException", IndexExpected),
            $"PutItem of an empty GSI key answered {ErrorRepr(got)}, expected " +
            $"{ErrorRepr(("ValidationException", IndexExpected))}");
        var held = Ids((await Scan(ddb, name)).Items);
        Ensure(held.SequenceEqual(["item3"]), $"the base table holds {TupleRepr(held)}, expected only the control ('item3',)");
        var gotIds = await IndexIdsUntil(ctx, ddb, name, "active", ["item3"]);
        Ensure(gotIds.SequenceEqual(["item3"]), $"the index answered {TupleRepr(gotIds)} for tag 'active'");

        var fixedItem = SeedItems()[0];
        fixedItem["tag"] = S("resolved");
        await ddb.PutItemAsync(name, fixedItem);
        held = Ids((await Scan(ddb, name)).Items);
        Ensure(
            held.SequenceEqual(["item1", "item3"]),
            $"after the identical id succeeds with a non-empty tag the table holds {TupleRepr(held)}, " +
            "expected ('item1', 'item3')");
        gotIds = await IndexIdsUntil(ctx, ddb, name, "resolved", ["item1"]);
        Ensure(gotIds.SequenceEqual(["item1"]), $"the index answered {TupleRepr(gotIds)} for tag 'resolved'");
    }

    /// <summary>The ids the by-tag index returns for tag, re-queried until they equal want or the cap ends.</summary>
    private static Task<List<string>> IndexIdsUntil(
        FidelityContext ctx, Amazon.DynamoDBv2.IAmazonDynamoDB ddb, string name, string tag, IReadOnlyList<string> want)
    {
        var left = ctx.TimeLeftSeconds;
        var cap = Math.Max(1.0, Math.Min(IndexPropagationCapS, left - 10.0));
        return FrcEstate.IndexIdsUntil(ddb, name, tag, want, cap, intervalSeconds: 1.0);
    }
}
