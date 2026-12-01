// Translated from behavioral/dynamodb/check_ddb_update_remove_of_partition_key_rejected_validationexception.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.ddb-update-remove-of-partition-key-rejected-validationexception</summary>
[Category("AwsEvaluationSuite")]
public sealed class DdbUpdateRemoveOfPartitionKeyRejectedValidationexception
{
    private const string Check = "ddb-update-remove-of-partition-key-rejected-validationexception";

    private static readonly (string Name, string Value)[] Record =
    [
        ("id", "PROD-EC2-063"),
        ("name", "search-indexer"),
        ("environment", "production"),
        ("created_by", "platform"),
        ("ec2_instance_id", "i-0ddd4"),
        ("ec2_instance_type", "r5.large"),
    ];

    /// <summary>
    /// A REMOVE naming the partition key is rejected and the item survives entirely intact.
    ///
    /// The rejection must be atomic: no other attribute in the same REMOVE is stripped, and the
    /// same expression without the key attribute then succeeds.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.ddb-update-remove-of-partition-key-rejected-validationexception")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;

        var table = FidelityContext.UniqueName("sim2real-scn-atomic-");
        await ddb.CreateKeyedTable(table, "id", Check);
        ctx.OnCleanup(() => ddb.DeleteTableAsync(table));
        await ddb.UntilActive(
            table, 180.0, last => $"table {table} reaches ACTIVE not met within 180.0s. Last result: {Py.Repr(last)}", intervalSeconds: 3.0);

        // --- full setup, verified before anything is broken.
        var item = Item([.. Record.Select(f => (f.Name, S(f.Value)))]);
        var key = Item(("id", S("PROD-EC2-063")));
        await ddb.PutItemAsync(table, item);
        var before = await ddb.ConsistentItem(table, key);
        Ensure(Py.Equal(before, item), $"setup did not store the record faithfully: {Py.Repr(before)}");

        // --- break exactly one thing: add the partition key to an otherwise valid REMOVE list.
        var (code, message) = (await Refusal(
            () => ddb.UpdateItemAsync(new UpdateItemRequest
            {
                TableName = table,
                Key = key,
                UpdateExpression = "REMOVE ec2_instance_id, ec2_instance_type, id",
            }),
            _ => "the call succeeded; real AWS rejects it, so there is no error code")).CodeAndMessage();
        Ensure(
            code == "ValidationException",
            $"a REMOVE naming the partition key must be rejected ValidationException, got {Py.Repr(code)} " +
            $"({Py.Repr(message)})");
        const string expected = "One or more parameter values were invalid: Cannot update attribute id. " +
            "This attribute is part of the key";
        Ensure(message == expected, $"expected message {Py.Repr(expected)}, got {Py.Repr(message)}");

        // --- the effect is absent, and absent ATOMICALLY: not one of the three attributes moved.
        var after = await ddb.ConsistentItem(table, key);
        Ensure(
            Py.Equal(after, before),
            $"the rejected expression was applied in part: the item went from {Py.Repr(before)} to {Py.Repr(after)}. " +
            "An UpdateItem that validates one clause at a time and stops is not atomic");

        // --- the positive control: the same expression without the key attribute succeeds.
        var resp = await ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = key,
            UpdateExpression = "REMOVE ec2_instance_id, ec2_instance_type",
            ReturnValues = ReturnValue.ALL_NEW,
        });
        var attrs = resp.Attributes;
        var names = Sorted(attrs.Keys);
        Ensure(
            Py.Equal(names, new[] { "created_by", "environment", "id", "name" }),
            "the control REMOVE should leave exactly the key plus the three preserved attributes, " +
            $"ALL_NEW reports {Py.Repr(names)} -- so the REMOVE machinery works and only naming the " +
            "key was ever rejected");
        Ensure(
            Py.Equal(attrs["id"], S("PROD-EC2-063")),
            $"the partition key must survive the control update: {Py.Repr(attrs.GetValueOrDefault("id"))}");
    }
}
