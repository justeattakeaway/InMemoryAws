// Translated from behavioral/dynamodb/check_get_item_projection_name_substitute_length_bound_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbBoundedWaits;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.get-item-projection-name-substitute-length-bound-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class GetItemProjectionNameSubstituteLengthBoundRejected
{
    private const string Check = "get-item-projection-name-substitute-length-bound-rejected";
    private const int MaxName = 65535;

    /// <summary>
    /// GetItem projects an attribute through a name substitute whose value is 65535 characters,
    /// and refuses the read when the substitute's value is 65536 characters long.
    ///
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/Constraints.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.get-item-projection-name-substitute-length-bound-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-behav-gipn-");
        await ddb.CreateKeyedTable(table, "pk", Check);
        ctx.OnCleanup(DropTable(ddb, table, waitMaxAttempts: 120));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 90);

        var widest = new string('g', MaxName);
        var key = Item(("pk", S("projected-row")));
        var stored = key.With((widest, S("behind-the-widest-name")), ("other", N("17")));
        await ddb.PutItemAsync(table, stored);

        Task<GetItemResponse> Project(string name) => ddb.GetItemAsync(new GetItemRequest
        {
            TableName = table,
            Key = key,
            ConsistentRead = true,
            ProjectionExpression = "#w",
            ExpressionAttributeNames = Names(("#w", name)),
        });

        var projected = (await Project(widest)).Item;
        Ensure(
            Py.Equal(projected, Item((widest, S("behind-the-widest-name")))),
            $"projecting the {MaxName}-character name should return only that attribute; got " +
            $"attributes of name lengths {NameLengths(projected)}");

        var over = widest + "g";
        var got = await RefusedWith(
            () => Project(over),
            answer => $"the call was expected to be refused but returned {answer[..Math.Min(300, answer.Length)]}");
        var want = (
            "ValidationException",
            $"Attribute name is too large, must be less than {MaxName + 1} bytes for key #w");
        Ensure(got == want, $"a {over.Length}-character substitute value gave {Py.Repr(got)}, expected {Py.Repr(want)}");

        var whole = await ddb.ConsistentItem(table, key);
        Ensure(
            Py.Equal(whole, stored),
            "the item should read back whole after the refused read; got attribute name lengths " +
            NameLengths(whole));
    }

    private static string NameLengths(Dictionary<string, AttributeValue>? item) => Py.Repr((item ?? []).Keys.Select(n => n.Length).Order().ToList());
}
