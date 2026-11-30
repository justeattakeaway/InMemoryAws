// Translated from behavioral/dynamodb/check_ddb_sfa_partiql_is_not_null_counts_a_missing_attribute_as_not_null.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SeededTable;
using static InMemoryAws.Tests.AwsEvaluationSuite.SfaEstate;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.ddb-sfa-partiql-is-not-null-counts-a-missing-attribute-as-not-null</summary>
[Category("AwsEvaluationSuite")]
public sealed class DdbSfaPartiqlIsNotNullCountsAMissingAttributeAsNotNull
{
    private const string Check = "ddb-sfa-partiql-is-not-null-counts-a-missing-attribute-as-not-null";

    /// <summary>
    /// PartiQL's IS NULL selects only the NULL-typed item; IS NOT NULL selects every other item,
    /// including ones that are missing the attribute entirely -- a missing attribute is not the same
    /// value as an explicit NULL.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.ddb-sfa-partiql-is-not-null-counts-a-missing-attribute-as-not-null")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var name = await MakeTable(ctx, Check, "pqnull");
        await Seed(ctx, name);
        await ddb.PutItemAsync(new PutItemRequest
        {
            TableName = name,
            Item = Item(("id", S("user-004")), ("timestamp", N("1700000006")), (Attr, Null())),
        });

        var isNull = await PartiQLIds(ddb, name, "\"status\" IS NULL");
        var notNull = await PartiQLIds(ddb, name, "\"status\" IS NOT NULL");
        var notMissing = await PartiQLIds(ddb, name, "\"status\" IS NOT MISSING");
        Ensure(
            isNull.SequenceEqual(["user-004"]),
            $"IS NULL returned {TupleRepr(isNull)}, expected only the NULL-typed ('user-004',) -- a MISSING " +
            "attribute is not NULL");
        Ensure(
            notNull.SequenceEqual(All),
            $"IS NOT NULL returned {TupleRepr(notNull)}, expected every seeded item {TupleRepr(All)}: the three " +
            "missing the attribute count as NOT NULL");
        List<string> want = [.. With.Append("user-004").Order(StringComparer.Ordinal)];
        Ensure(notMissing.SequenceEqual(want), $"IS NOT MISSING returned {TupleRepr(notMissing)}, expected {TupleRepr(want)}");
    }
}
