// Translated from behavioral/dynamodb/check_ddb_gsi_two_indexes_share_one_attribute_in_different_roles.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.GsiEstate;
using static InMemoryAws.Tests.AwsEvaluationSuite.SeededTable;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.ddb-gsi-two-indexes-share-one-attribute-in-different-roles</summary>
[Category("AwsEvaluationSuite")]
public sealed class DdbGsiTwoIndexesShareOneAttributeInDifferentRoles
{
    private const string Check = "ddb-gsi-two-indexes-share-one-attribute-in-different-roles";

    /// <summary>
    /// Chosen so a single CreationTime value and a single TaskStatus value each have a known HASH-role query answer,
    /// and so TaskStatus and CreationTime each have a RANGE-role value strictly above the others under one partition.
    /// </summary>
    private static readonly GsiRow[] Rows =
    [
        new("RC1", "RT1", "MID", 100, "userA", "P1", "role probe 1"),
        new("RC2", "RT2", "MID", 500, "userA", "P1", "role probe 2"),
        new("RC3", "RT3", "AAA", 900, "userA", "P1", "role probe 3"),
        new("RC4", "RT4", "ZZZ", 999, "userA", "P1", "role probe 4"),
    ];

    /// <summary>
    /// A KeyConditionExpression operator is legal or refused by the attribute's role IN THAT INDEX,
    /// not by its name: CreationTime demands equality where it is a HASH key and accepts a comparison
    /// where a different index holds it as the RANGE key, and the same holds for TaskStatus.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.ddb-gsi-two-indexes-share-one-attribute-in-different-roles")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var name = await CreateTable(ctx, Check, "sim2real-ddbgsi-role-");
        await Seed(ctx, name, Rows);
        var arrivedCt = await PollIndexCount(ddb, name, "CreationTime", Rows.Length);
        Ensure(
            arrivedCt == Rows.Length,
            $"the CreationTime index held {arrivedCt} of {Rows.Length} rows; nothing below grades until it drains");
        var arrivedTsct = await PollIndexCount(ddb, name, "TaskStatus_CreationTime", Rows.Length);
        Ensure(
            arrivedTsct == Rows.Length,
            $"the TaskStatus_CreationTime index held {arrivedTsct} of {Rows.Length} rows; nothing below grades until it drains");

        Task<QueryResponse> Query(string index, string condition, params (string, AttributeValue)[] values) =>
            ddb.QueryAsync(new QueryRequest
            {
                TableName = name,
                IndexName = index,
                KeyConditionExpression = condition,
                ExpressionAttributeValues = Item(values),
            });
        static List<string> ContentIds(QueryResponse r) => [.. r.Items.Select(i => i["ContentId"].S)];

        // CreationTime is the sole HASH key of "CreationTime": equality resolves it.
        var hashOk = await Query("CreationTime", "CreationTime = :v", (":v", N("100")));
        Ensure(
            ContentIds(hashOk).SequenceEqual(["RC1"]),
            $"equality on the CreationTime index's own HASH key returned {Py.Repr(ContentIds(hashOk))}, expected ['RC1']");
        // Break exactly the operator: a comparison where only equality is legal on a HASH key.
        var (code, message) = await Error(() => Query("CreationTime", "CreationTime > :v", (":v", N("100"))));
        Ensure(
            (code, message) == ("ValidationException", "Query key condition not supported"),
            "a comparison operator on CreationTime, which is a HASH key on this index, raised " +
            $"{ErrorRepr((code, message))}, expected ('ValidationException', 'Query key condition not " +
            "supported')");
        // The same attribute, as the RANGE key of a different index, accepts that very operator.
        var rangeOk = await Query("TaskStatus_CreationTime", "TaskStatus = :st AND CreationTime > :v", (":st", S("MID")), (":v", N("100")));
        Ensure(
            ContentIds(rangeOk).SequenceEqual(["RC2"]),
            "'TaskStatus = MID AND CreationTime > 100' on TaskStatus_CreationTime, where CreationTime " +
            $"is the RANGE key, returned {Py.Repr(ContentIds(rangeOk))}, expected " +
            "['RC2'] -- the same operator real AWS just refused on CreationTime's HASH role");

        // TaskStatus is the HASH key of "TaskStatus_CreationTime": a comparison there is refused too.
        var (code2, message2) = await Error(() => Query("TaskStatus_CreationTime", "TaskStatus > :v", (":v", S("AAA"))));
        Ensure(
            (code2, message2) == ("ValidationException", "Query key condition not supported"),
            "a comparison operator on TaskStatus, which is a HASH key on this index, raised " +
            $"{ErrorRepr((code2, message2))}, expected ('ValidationException', 'Query key condition not " +
            "supported')");
        // The same attribute, as the RANGE key of yet another index, accepts that operator.
        var rangeOk2 = await Query("AssignedTo_TaskStatus", "AssignedTo = :who AND TaskStatus > :v", (":who", S("userA")), (":v", S("MID")));
        Ensure(
            ContentIds(rangeOk2).SequenceEqual(["RC4"]),
            "'AssignedTo = userA AND TaskStatus > MID' on AssignedTo_TaskStatus, where TaskStatus is " +
            $"the RANGE key, returned {Py.Repr(ContentIds(rangeOk2))}, expected " +
            "['RC4'] -- the same operator real AWS just refused on TaskStatus's HASH role");
    }
}
