// Translated from behavioral/dynamodb/check_update_item_condition_compares_size_of_two_attributes.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.update-item-condition-compares-size-of-two-attributes</summary>
[Category("AwsEvaluationSuite")]
public sealed class UpdateItemConditionComparesSizeOfTwoAttributes
{
    private const string Check = "update-item-condition-compares-size-of-two-attributes";

    /// <summary>
    /// Both sides of an UpdateItem condition comparison may be size() of different attribute types
    /// (set count, list length, byte count, string length); each of = <> < <= > >= applies the write
    /// when true and refuses it when false, with < and > false at equal sizes.
    ///
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/Expressions.OperatorsAndFunctions.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.update-item-condition-compares-size-of-two-attributes")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-szcmp-");
        await ddb.CreateKeyedTable(table, "pk", Check);
        ctx.OnCleanup(DropTable(ddb, table, waitMaxAttempts: 90));
        await ddb.UntilActive(table, 120.0, status => $"table {table} still {Py.Repr(status)} after 120.0s");

        var key = Item(("pk", S("shapes")));
        await ddb.PutItemAsync(table, Item(
            ("pk", S("shapes")),
            ("crew_ss", SS("ada", "bo", "cy")), // 3 members
            ("steps_l", L(N("7"), S("seven"))), // 2 elements
            ("raw_b", B([0x00, 0x01, 0x02])), // 3 bytes
            ("word_s", S("wxyz")), // 4 characters
            ("applied", N("0"))));

        Task<UpdateItemResponse> Gated(string condition) => ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = key,
            UpdateExpression = "ADD applied :inc",
            ConditionExpression = condition,
            ExpressionAttributeValues = Item((":inc", N("1"))),
            ReturnValues = ReturnValue.UPDATED_NEW,
        });

        string[] holding =
        [
            "size(crew_ss) = size(raw_b)",
            "size(word_s) <> size(raw_b)",
            "size(steps_l) < size(word_s)",
            "size(raw_b) <= size(crew_ss)",
            "size(crew_ss) > size(steps_l)",
            "size(word_s) >= size(crew_ss)",
        ];
        for (var n = 1; n <= holding.Length; n++)
        {
            var condition = holding[n - 1];
            var output = await Gated(condition);
            var count = n.ToString(System.Globalization.CultureInfo.InvariantCulture);
            Ensure(
                Py.Equal(output.Attributes, Item(("applied", N(count)))),
                $"{Py.Repr(condition)} holds on the stored item and should apply ADD #{n}; got {Py.Repr(output.Attributes)}");
        }

        string[] refused =
        [
            "size(crew_ss) = size(steps_l)",
            "size(raw_b) <> size(crew_ss)",
            "size(crew_ss) < size(raw_b)",
            "size(word_s) <= size(raw_b)",
            "size(raw_b) > size(crew_ss)",
            "size(steps_l) >= size(raw_b)",
        ];
        foreach (var condition in refused)
        {
            var got = await RefusedWith(() => Gated(condition), answer => $"{Py.Repr(condition)} is false on the stored item but applied: {answer}");
            Ensure(Py.Equal(got, ConditionFailed), $"{Py.Repr(condition)} is false on the stored item and answered {Py.Repr(got)}");
        }

        var final = (await ddb.ConsistentItem(table, key))!;
        Ensure(
            Py.Equal(final["applied"], N(holding.Length.ToString(System.Globalization.CultureInfo.InvariantCulture))),
            $"only the {holding.Length} holding comparisons may land; applied is {Py.Repr(final["applied"])}");
        Ensure(
            Py.Equal(final["raw_b"], B([0x00, 0x01, 0x02])) && Py.Equal(final["word_s"], S("wxyz")),
            $"the compared attributes changed: raw_b={Py.Repr(final["raw_b"])} word_s={Py.Repr(final["word_s"])}");
    }
}
