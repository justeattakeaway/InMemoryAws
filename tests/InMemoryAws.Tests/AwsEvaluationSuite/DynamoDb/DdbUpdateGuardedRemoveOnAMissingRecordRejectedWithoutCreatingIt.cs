// Translated from behavioral/dynamodb/check_ddb_update_guarded_remove_on_a_missing_record_rejected_without_creating_it.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.ddb-update-guarded-remove-on-a-missing-record-rejected-without-creating-it</summary>
[Category("AwsEvaluationSuite")]
public sealed class DdbUpdateGuardedRemoveOnAMissingRecordRejectedWithoutCreatingIt
{
    private const string Check = "ddb-update-guarded-remove-on-a-missing-record-rejected-without-creating-it";

    private static readonly (string Name, string Value)[][] Seed =
    [
        [("id", "PROD-EC2-015"), ("name", "orders-api"), ("environment", "production"),
            ("created_by", "platform"), ("ec2_instance_id", "i-0aaa1"), ("ec2_instance_type", "m5.large")],
        [("id", "PROD-EC2-027"), ("name", "billing-worker"), ("environment", "staging"),
            ("created_by", "platform"), ("ec2_instance_id", "i-0bbb2"), ("ec2_instance_type", "c5.xlarge")],
        [("id", "PROD-LAMBDA-002"), ("name", "thumbnailer"), ("environment", "production"),
            ("created_by", "media")],
    ];

    private const string Strip = "REMOVE ec2_instance_id, ec2_instance_type";
    private const string Guard = "attribute_exists(id)";
    private const string Missing = "PROD-EC2-099";

    /// <summary>
    /// A REMOVE guarded by attribute_exists(id) on an unknown id fails ConditionalCheckFailedException and creates no item.
    ///
    /// The same guarded strip succeeds on a stored record, and on a record without the attributes it is a no-op.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.ddb-update-guarded-remove-on-a-missing-record-rejected-without-creating-it")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = await MakeTable(ctx, ddb);

        Task<UpdateItemResponse> StripRecord(string rid) => ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = Item(("id", S(rid))),
            UpdateExpression = Strip,
            ConditionExpression = Guard,
            ReturnValues = ReturnValue.UPDATED_OLD,
        });

        // Positive control: the guarded strip on a stored record removes and reports both attributes.
        var old = (await StripRecord("PROD-EC2-015")).Attributes;
        Ensure(
            Py.Equal(old, Item(("ec2_instance_id", S("i-0aaa1")), ("ec2_instance_type", S("m5.large")))),
            $"UPDATED_OLD of the guarded strip on PROD-EC2-015 reported {Py.Repr(old)}, expected the two " +
            "removed attributes with their stored values");

        // Refusal: the same call on an id that was never written.
        var got = (await Refusal(() => StripRecord(Missing), _ => "the call SUCCEEDED; a guarded update of a missing item must be refused")).CodeAndMessage();
        Ensure(
            Py.Equal(got, ConditionFailed),
            $"the guarded strip on unknown id {Py.Repr(Missing)} raised {Py.Repr(got)}, expected " +
            "('ConditionalCheckFailedException', 'The conditional request failed')");
        var phantom = await ddb.ConsistentItem(table, Item(("id", S(Missing))));
        Ensure(phantom is null, $"the refused update still created {Py.Repr(Missing)}: GetItem returned {Py.Repr(phantom)}");
        var seededIds = Sorted(Seed.Select(i => i[0].Value));
        var ids = await AllIds(ddb, table);
        Ensure(Py.Equal(ids, seededIds), $"the table holds {Py.Repr(await AllIds(ddb, table))} after the refusal, expected only the seeded ids");

        // A stored record without the attributes: the guard passes and REMOVE changes nothing.
        var noop = await StripRecord("PROD-LAMBDA-002");
        Ensure(
            noop.Attributes is null,
            $"UPDATED_OLD on a record lacking both attributes reported {Py.Repr(noop.Attributes)}; " +
            "nothing was removed, so no attributes are returned");
        var lam = await ddb.ConsistentItem(table, Item(("id", S("PROD-LAMBDA-002"))));
        Ensure(Py.Equal(lam, Record(Seed[2])), $"the record without ec2 attributes changed to {Py.Repr(lam)}");

        // Restore: once the record exists, the identical call succeeds.
        await ddb.PutItemAsync(table, Item(
            ("id", S(Missing)), ("name", S("late-joiner")),
            ("ec2_instance_id", S("i-0ddd4")), ("ec2_instance_type", S("t3.small"))));
        var restored = (await StripRecord(Missing)).Attributes;
        Ensure(
            Py.Equal(restored, Item(("ec2_instance_id", S("i-0ddd4")), ("ec2_instance_type", S("t3.small")))),
            $"the identical guarded strip on the now-stored {Py.Repr(Missing)} reported {Py.Repr(restored)}");
        var after = await ddb.ConsistentItem(table, Item(("id", S(Missing))));
        Ensure(
            Py.Equal(after, Item(("id", S(Missing)), ("name", S("late-joiner")))),
            $"{Py.Repr(Missing)} reads back as {Py.Repr(after)} after the strip, expected id and name only");
    }

    private static Dictionary<string, AttributeValue> Record((string Name, string Value)[] fields) =>
        Item([.. fields.Select(f => (f.Name, S(f.Value)))]);

    /// <summary>A fresh on-demand table keyed by id, seeded with the three records.</summary>
    private static async Task<string> MakeTable(FidelityContext ctx, IAmazonDynamoDB ddb)
    {
        var table = FidelityContext.UniqueName("sim2real-scn-servers-");
        await ddb.CreateKeyedTable(table, "id", Check);
        ctx.OnCleanup(() => ddb.DeleteTableAsync(table));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 250);
        foreach (var item in Seed)
        {
            await ddb.PutItemAsync(table, Record(item));
        }

        return table;
    }

    /// <summary>Every id in the table, from a paginated strongly consistent scan.</summary>
    private static async Task<List<string>> AllIds(IAmazonDynamoDB ddb, string table)
    {
        var ids = new List<string>();
        var request = new ScanRequest { TableName = table, ProjectionExpression = "id", ConsistentRead = true };
        while (true)
        {
            var response = await ddb.ScanAsync(request);
            ids.AddRange(response.Items.Select(i => i["id"].S));
            if (response.LastEvaluatedKey is null || response.LastEvaluatedKey.Count == 0)
            {
                return Sorted(ids);
            }

            request.ExclusiveStartKey = response.LastEvaluatedKey;
        }
    }
}
