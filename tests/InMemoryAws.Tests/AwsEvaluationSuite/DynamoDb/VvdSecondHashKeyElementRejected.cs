// Translated from behavioral/dynamodb/check_vvd_second_hash_key_element_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.vvd-second-hash-key-element-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class VvdSecondHashKeyElementRejected
{
    private const string Check = "vvd-second-hash-key-element-rejected";

    /// <summary>
    /// A two-element key schema whose second element is HASH, not RANGE, is refused with no
    /// table created; the identical schema with RANGE second is accepted.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.vvd-second-hash-key-element-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var name = FidelityContext.UniqueName("sim2real-vvd-hh-");
        ctx.OnCleanup(() => VvdTables.Drop(ddb, name));

        var (code, message) = await TableInventory.Error(() => ddb.CreateTableAsync(new CreateTableRequest
        {
            TableName = name,
            BillingMode = BillingMode.PAY_PER_REQUEST,
            AttributeDefinitions = [new("PK", ScalarAttributeType.S), new("SK", ScalarAttributeType.S)],
            KeySchema = [new("PK", KeyType.HASH), new("SK", KeyType.HASH)],
            Tags = [new Tag { Key = "sim2real", Value = Check }],
        }));
        Ensure(code == "ValidationException", $"two HASH key elements raised {Py.Repr(code)}");
        var expected = "Invalid KeySchema: The second KeySchemaElement is not a RANGE key type";
        Ensure(message == expected, $"two HASH key elements: message {Py.Repr(message)}, expected {Py.Repr(expected)}");

        (code, message) = await TableInventory.Error(() => ddb.DescribeTableAsync(name));
        Ensure(code == "ResourceNotFoundException", $"after the refusal DescribeTable answered {Py.Repr(code)}");
        expected = $"Requested resource not found: Table: {name} not found";
        Ensure(message == expected, $"after the refusal DescribeTable message was {Py.Repr(message)}, expected {Py.Repr(expected)}");

        // Positive control: HASH then RANGE is accepted.
        var t = await VvdTables.PkSkTable(ctx, ddb, name, [("sim2real", Check)]);
        Ensure(t.KeySchema.Select(k => k.KeyType?.Value).SequenceEqual(["HASH", "RANGE"]),
            $"the control key types are {Py.Repr(DynamoDbTableChecks.KeySchemaDicts(t.KeySchema))}");
    }
}
