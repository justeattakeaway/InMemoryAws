// Translated from behavioral/dynamodb/check_update_item_attribute_not_exists_on_present_string_set_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.update-item-attribute-not-exists-on-present-string-set-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class UpdateItemAttributeNotExistsOnPresentStringSetRejected
{
    private const string Check = "update-item-attribute-not-exists-on-present-string-set-rejected";

    /// <summary>
    /// attribute_not_exists on a string-set attribute the item holds is false, so UpdateItem is
    /// refused unapplied; on an absent name it is true, and once the set is removed the same call applies.
    ///
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/Expressions.OperatorsAndFunctions.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.update-item-attribute-not-exists-on-present-string-set-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var tname = FidelityContext.UniqueName("sim2real-ssnotex-");
        await ddb.CreateKeyedTable(tname, "user", Check);
        ctx.OnCleanup(DropTable(ddb, tname, waitMaxAttempts: 90));
        await ddb.WaitForTableExists(tname, delaySeconds: 2, maxAttempts: 90);

        var key = Item(("user", S("member-42")));
        await ddb.PutItemAsync(tname, Item(("user", S("member-42")), ("roles", SS("reader", "editor"))));

        Task<UpdateItemResponse> Guarded(string attr, string flag) => ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = tname,
            Key = key,
            UpdateExpression = "SET #flag = :on",
            ConditionExpression = "attribute_not_exists(#probe)",
            ExpressionAttributeNames = Names(("#flag", flag), ("#probe", attr)),
            ExpressionAttributeValues = Item((":on", Bool(true))),
            ReturnValuesOnConditionCheckFailure = ReturnValuesOnConditionCheckFailure.ALL_OLD,
        });

        var exc = await Refusal(
            () => Guarded("roles", "onboarded"),
            answer => $"expected a refused conditional update, got {answer}");
        var got = exc.CodeAndMessage();
        Ensure(
            Py.Equal(got, ConditionFailed),
            $"attribute_not_exists(roles) with roles a present string set answered {Py.Repr(got)}");
        var old = exc.OldItem();
        Ensure(
            old is not null && Py.Equal(Sorted(old["roles"].SS), new[] { "editor", "reader" }),
            $"the refused update returned old item {Py.Repr(old)}, expected roles {{reader, editor}}");
        var after = (await ddb.ConsistentItem(tname, key))!;
        Ensure(!after.ContainsKey("onboarded"), $"the refused update still wrote onboarded: {Py.Repr(after)}");

        await Guarded("groups", "invited");
        after = (await ddb.ConsistentItem(tname, key))!;
        Ensure(
            Py.Equal(after.GetValueOrDefault("invited"), Bool(true)),
            $"attribute_not_exists on the absent name 'groups' did not let the update apply: {Py.Repr(after)}");

        await ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = tname,
            Key = key,
            UpdateExpression = "REMOVE #r",
            ExpressionAttributeNames = Names(("#r", "roles")),
        });
        await Guarded("roles", "onboarded");
        var final = (await ddb.ConsistentItem(tname, key))!;
        Ensure(
            Py.Equal(final.GetValueOrDefault("onboarded"), Bool(true)) && !final.ContainsKey("roles"),
            $"after REMOVE roles the same conditional update should apply; item is {Py.Repr(final)}");
    }
}
