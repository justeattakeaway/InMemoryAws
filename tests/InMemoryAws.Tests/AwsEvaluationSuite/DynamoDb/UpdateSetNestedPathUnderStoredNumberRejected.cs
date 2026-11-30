// Translated from behavioral/dynamodb/check_update_set_nested_path_under_stored_number_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.update-set-nested-path-under-stored-number-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class UpdateSetNestedPathUnderStoredNumberRejected
{
    private const string Check = "update-set-nested-path-under-stored-number-rejected";

    private static readonly (string Code, string Message) PathRefusal =
        ("ValidationException", "The document path provided in the update expression is invalid for update");

    /// <summary>
    /// SET through a one- or two-level dotted path under a stored number is refused as an
    /// invalid document path and writes nothing; the same paths under a stored map are set.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.update-set-nested-path-under-stored-number-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var tname = FidelityContext.UniqueName("sim2real-numpath-");
        await ddb.CreateKeyedTable(tname, "order_id", Check);
        ctx.OnCleanup(DropTable(ddb, tname, waitMaxAttempts: 60));
        await ddb.WaitForTableExists(tname, delaySeconds: 2, maxAttempts: 60);

        var key = Item(("order_id", S("ord-5521")));
        await ddb.PutItemAsync(tname, Item(
            ("order_id", S("ord-5521")),
            ("gross_kg", N("12.5")),
            ("pkg_info", M(("inner_box", M())))));

        var oneLevel = (await Refusal(
            () => ddb.UpdateItemAsync(new UpdateItemRequest
            {
                TableName = tname,
                Key = key,
                UpdateExpression = "SET gross_kg.mass_unit = :u",
                ExpressionAttributeValues = Item((":u", S("kg"))),
            }),
            answer => $"UpdateItem was accepted: {answer}")).CodeAndMessage();
        Ensure(Py.Equal(oneLevel, PathRefusal), $"SET gross_kg.mass_unit on a number answered {Py.Repr(oneLevel)}");

        var twoLevel = (await Refusal(
            () => ddb.UpdateItemAsync(new UpdateItemRequest
            {
                TableName = tname,
                Key = key,
                UpdateExpression = "SET gross_kg.inner_box.mass_unit = :u, audited_at = :u",
                ExpressionAttributeValues = Item((":u", S("kg"))),
            }),
            answer => $"UpdateItem was accepted: {answer}")).CodeAndMessage();
        Ensure(
            Py.Equal(twoLevel, PathRefusal),
            $"SET gross_kg.inner_box.mass_unit on a number answered {Py.Repr(twoLevel)}");

        var unchanged = (await ddb.ConsistentItem(tname, key))!;
        Ensure(Py.Equal(unchanged["gross_kg"], N("12.5")), $"the number became {Py.Repr(unchanged["gross_kg"])}");
        Ensure(!unchanged.ContainsKey("audited_at"), $"a refused update still wrote audited_at: {Py.Repr(unchanged)}");

        var applied = (await ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = tname,
            Key = key,
            UpdateExpression = "SET pkg_info.mass_unit = :u, pkg_info.inner_box.mass_unit = :u",
            ExpressionAttributeValues = Item((":u", S("kg"))),
            ReturnValues = ReturnValue.ALL_NEW,
        })).Attributes;
        Ensure(
            Py.Equal(applied["pkg_info"], M(("mass_unit", S("kg")), ("inner_box", M(("mass_unit", S("kg")))))),
            $"SET under a map gave {Py.Repr(applied["pkg_info"])}");
        var final = await ddb.ConsistentItem(tname, key);
        Ensure(Py.Equal(final, applied), $"read-back {Py.Repr(final)} differs from ALL_NEW {Py.Repr(applied)}");
    }
}
