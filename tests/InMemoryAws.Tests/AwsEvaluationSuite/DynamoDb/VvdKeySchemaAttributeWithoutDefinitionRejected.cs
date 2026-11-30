// Translated from behavioral/dynamodb/check_vvd_key_schema_attribute_without_definition_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.vvd-key-schema-attribute-without-definition-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class VvdKeySchemaAttributeWithoutDefinitionRejected
{
    /// <summary>
    /// A key element with no attribute definition is still refused when AttributeDefinitions has
    /// the same length as KeySchema, so the count matching the size cannot mask the name mismatch.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.vvd-key-schema-attribute-without-definition-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var name = FidelityContext.UniqueName("sim2real-vvd-def-");
        ctx.OnCleanup(DynamoDbItemChecks.DropTable(ddb, name));

        var (code, message) = await TableInventory.Error(() => ddb.CreateTableAsync(new CreateTableRequest
        {
            TableName = name,
            BillingMode = BillingMode.PAY_PER_REQUEST,
            AttributeDefinitions = [new("PK", ScalarAttributeType.S), new("EXTRA", ScalarAttributeType.S)],
            KeySchema = [new("PK", KeyType.HASH), new("SK", KeyType.RANGE)],
        }));
        Ensure(code == "ValidationException", $"a same-size but mismatched key/definition set raised {Py.Repr(code)}");
        const string expectedMsg =
            "One or more parameter values were invalid: Some index key attributes are not defined in "
            + "AttributeDefinitions. Keys: [SK, PK], AttributeDefinitions: [EXTRA, PK]";
        Ensure(message == expectedMsg, $"expected message {Py.Repr(expectedMsg)}, got {Py.Repr(message)}");

        var (existsCode, existsMsg) = await TableInventory.Error(() => ddb.DescribeTableAsync(name));
        Ensure(existsCode == "ResourceNotFoundException", $"a rejected CreateTable must not leave a table behind, got {Py.Repr(existsCode)}");
        var expectedNf = $"Requested resource not found: Table: {name} not found";
        Ensure(existsMsg == expectedNf, $"expected message {Py.Repr(expectedNf)}, got {Py.Repr(existsMsg)}");

        // Positive control: the matched pair is accepted once AttributeDefinitions and KeySchema agree.
        var t = await VvdTables.PkSkTable(ctx, ddb, name, tags: null, maxAttempts: 250, registerCleanup: false);
        Ensure(t.KeySchema.Select(k => k.AttributeName).SequenceEqual(["PK", "SK"]),
            $"the control table keys are {Py.Repr(DynamoDbTableChecks.KeySchemaDicts(t.KeySchema))}");
        Ensure(t.AttributeDefinitions.Select(a => a.AttributeName).ToHashSet().SetEquals(["PK", "SK"]),
            $"the control table definitions are {Py.Repr(t.AttributeDefinitions.Select(a => a.AttributeName).ToList())}");
    }
}
