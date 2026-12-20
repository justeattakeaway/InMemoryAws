// Translated from behavioral/dynamodb/check_update_item_attribute_exists_holds_on_empty_binary_and_binary_list_element.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.update-item-attribute-exists-holds-on-empty-binary-and-binary-list-element</summary>
[Category("AwsEvaluationSuite")]
public sealed class UpdateItemAttributeExistsHoldsOnEmptyBinaryAndBinaryListElement
{
    private const string Check = "update-item-attribute-exists-holds-on-empty-binary-and-binary-list-element";

    /// <summary>
    /// attribute_exists holds for a zero-length Binary attribute and for a Binary list element,
    /// so each guarded UpdateItem writes; an index past the list's end fails and writes nothing.
    ///
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/Expressions.OperatorsAndFunctions.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.update-item-attribute-exists-holds-on-empty-binary-and-binary-list-element")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-ddb-aeb-");
        await ddb.CreateKeyedTable(table, "pk", Check);
        ctx.OnCleanup(DropTable(ddb, table));
        await ddb.UntilActive(table, BudgetSeconds(ctx), status => $"table {Py.Repr(table)} still {Py.Repr(status)} when the wait ran out");

        var key = Item(("pk", S("blob-1")));
        await ddb.PutItemAsync(table, Item(
            ("pk", S("blob-1")),
            ("digest", B(Array.Empty<byte>())),
            ("chunks", L(B([0x00, 0x01]), B([0xff]))),
            ("marks", SS("start"))));

        Task<UpdateItemResponse> Mark(string condition, string tag) => ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = key,
            UpdateExpression = "ADD marks :m",
            ConditionExpression = condition,
            ExpressionAttributeValues = Item((":m", SS(tag))),
            ReturnValues = ReturnValue.UPDATED_NEW,
        });

        var first = await Mark("attribute_exists(digest)", "empty-binary");
        Ensure(
            Py.Equal(Sorted(first.Attributes["marks"].SS), Sorted(["start", "empty-binary"])),
            $"guard on the empty binary returned {Py.Repr(first.Attributes)}");

        var second = await Mark("attribute_exists(chunks[1])", "list-element");
        Ensure(
            Py.Equal(Sorted(second.Attributes["marks"].SS), Sorted(["start", "empty-binary", "list-element"])),
            $"guard on the binary list element returned {Py.Repr(second.Attributes)}");

        var got = await RefusedWith(() => Mark("attribute_exists(chunks[2])", "past-end"), answer => $"the call was expected to be refused but returned {answer}");
        Ensure(Py.Equal(got, ConditionFailed), $"attribute_exists on the index past the list's end answered {Py.Repr(got)}");

        var stored = (await ddb.ConsistentItem(table, key))!;
        Ensure(
            Py.Equal(Sorted(stored["marks"].SS), Sorted(["start", "empty-binary", "list-element"])),
            $"marks read back as {Py.Repr(stored["marks"])}; the refused write must add nothing");
        Ensure(Py.Equal(stored["digest"], B(Array.Empty<byte>())), $"the empty binary read back as {Py.Repr(stored["digest"])}");
        Ensure(
            Py.Equal(stored["chunks"], L(B([0x00, 0x01]), B([0xff]))),
            $"the binary list read back as {Py.Repr(stored["chunks"])}");
    }
}
