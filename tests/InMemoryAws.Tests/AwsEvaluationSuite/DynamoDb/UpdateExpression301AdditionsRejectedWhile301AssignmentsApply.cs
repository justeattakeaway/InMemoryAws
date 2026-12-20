// Translated from behavioral/dynamodb/check_update_expression_301_additions_rejected_while_301_assignments_apply.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using System.Globalization;
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.update-expression-301-additions-rejected-while-301-assignments-apply</summary>
[Category("AwsEvaluationSuite")]
public sealed class UpdateExpression301AdditionsRejectedWhile301AssignmentsApply
{
    private const string Check = "update-expression-301-additions-rejected-while-301-assignments-apply";

    private static readonly (string Code, string Message) OverCap = (
        "ValidationException",
        "1 validation error detected: Invalid UpdateExpression: " +
        "The expression contains too many operators; operator count: 301");

    /// <summary>
    /// An UpdateExpression's 300-operator cap counts each + but not SET's =: 301 additions are
    /// refused and write nothing, 300 additions write every sum, and 301 plain assignments apply.
    ///
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/Constraints.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.update-expression-301-additions-rejected-while-301-assignments-apply")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-updcap-");
        await ddb.CreateKeyedTable(table, "pk", Check);
        ctx.OnCleanup(DropTable(ddb, table, waitMaxAttempts: 90));
        await ddb.UntilActive(table, 120, _ => "the table did not become ACTIVE within 120 s");

        var key = Item(("pk", S("tally")));
        await ddb.PutItemAsync(table, key);
        var three = Item((":n", N("3")));

        var got = await RefusedWith(
            () => ddb.UpdateItemAsync(new UpdateItemRequest { TableName = table, Key = key, UpdateExpression = Sums("s", 301), ExpressionAttributeValues = three }),
            answer => $"the request was expected to be refused but was accepted: {answer}");
        Ensure(Py.Equal(got, OverCap), $"301 additions answered {Py.Repr(got)}, expected {Py.Repr(OverCap)}");
        var stored = (await ddb.ConsistentItem(table, key))!;
        Ensure(Py.Equal(stored, key), $"the refused update left the item as {Py.Repr(Sorted(stored.Keys))} attributes");

        await ddb.UpdateItemAsync(new UpdateItemRequest { TableName = table, Key = key, UpdateExpression = Sums("s", 300), ExpressionAttributeValues = three });
        stored = (await ddb.ConsistentItem(table, key))!;
        var sums = stored.Where(kv => kv.Key != "pk").ToDictionary(kv => kv.Key, kv => kv.Value, StringComparer.Ordinal);
        var expected = Enumerable.Range(0, 300).ToDictionary(i => $"s{i}", _ => N("6"), StringComparer.Ordinal);
        var wrong = Sorted(sums.Keys.Union(expected.Keys)
            .Where(name => !Py.Equal(sums.GetValueOrDefault(name), expected.GetValueOrDefault(name))));
        Ensure(
            wrong.Count == 0,
            $"300 additions of 3 + 3 stored {sums.Count} attributes; {wrong.Count} differ from 6, " +
            $"first {Py.Repr(wrong.Take(3).Select(name => (name, sums.GetValueOrDefault(name))).ToList())}");

        await ddb.UpdateItemAsync(new UpdateItemRequest { TableName = table, Key = key, UpdateExpression = Plain("p", 301), ExpressionAttributeValues = three });
        stored = (await ddb.ConsistentItem(table, key))!;
        var plain = stored.Where(kv => kv.Key.StartsWith('p') && kv.Key != "pk").ToDictionary(kv => kv.Key, kv => kv.Value, StringComparer.Ordinal);
        Ensure(
            Py.Equal(plain, Enumerable.Range(0, 301).ToDictionary(i => $"p{i}", _ => N("3"), StringComparer.Ordinal)),
            $"301 plain assignments stored {plain.Count} p-attributes, expected 301 each equal to 3");
        Ensure(stored.Count == 1 + 300 + 301, $"the item holds {stored.Count} attributes, expected 602");
    }

    /// <summary>A SET of <paramref name="count"/> actions each holding one <c>+</c>: <paramref name="count"/> operators.</summary>
    private static string Sums(string prefix, int count) =>
        "SET " + string.Join(",", Enumerable.Range(0, count).Select(i => string.Create(CultureInfo.InvariantCulture, $"{prefix}{i}=:n+:n")));

    /// <summary>A SET of <paramref name="count"/> plain assignments: the <c>=</c> of SET is not an operator.</summary>
    private static string Plain(string prefix, int count) =>
        "SET " + string.Join(",", Enumerable.Range(0, count).Select(i => string.Create(CultureInfo.InvariantCulture, $"{prefix}{i}=:n")));
}
