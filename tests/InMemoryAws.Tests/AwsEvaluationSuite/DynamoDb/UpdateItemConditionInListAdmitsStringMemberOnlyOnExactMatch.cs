// Translated from behavioral/dynamodb/check_update_item_condition_in_list_admits_string_member_only_on_exact_match.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Globalization;
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.update-item-condition-in-list-admits-string-member-only-on-exact-match</summary>
[Category("AwsEvaluationSuite")]
public sealed class UpdateItemConditionInListAdmitsStringMemberOnlyOnExactMatch
{
    private const string Check = "update-item-condition-in-list-admits-string-member-only-on-exact-match";

    /// <summary>
    /// A ConditionExpression `path IN (...)` on a String attribute admits the update when one
    /// list member equals the stored string exactly; a list of only case or prefix variants does not.
    ///
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/Expressions.OperatorsAndFunctions.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.update-item-condition-in-list-admits-string-member-only-on-exact-match")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var name = FidelityContext.UniqueName("sim2real-ddb-instr-");
        await ddb.CreateKeyedTable(name, "sku", Check);
        ctx.OnCleanup(DropTable(ddb, name));
        var budget = Math.Max(20.0, ctx.TimeLeftSeconds - 40.0);
        await ddb.UntilActive(
            name,
            budget,
            status => $"table never reached ACTIVE in {budget.ToString("F0", CultureInfo.InvariantCulture)}s; last status {Py.Repr(status)}");

        var key = Item(("sku", S("widget-7")));
        await ddb.PutItemAsync(name, Item(("sku", S("widget-7")), ("shade", S("teal")), ("stage", N("0"))));

        async Task<Dictionary<string, AttributeValue>> Stored() => (await ddb.ConsistentItem(name, key))!;

        Task<UpdateItemResponse> Bump(string stage, params string[] candidates)
        {
            var placeholders = candidates.Select((_, i) => $":c{i}").ToList();
            var values = new Dictionary<string, AttributeValue>(StringComparer.Ordinal);
            for (var i = 0; i < candidates.Length; i++)
            {
                values[placeholders[i]] = S(candidates[i]);
            }

            values[":st"] = N(stage);
            return ddb.UpdateItemAsync(new UpdateItemRequest
            {
                TableName = name,
                Key = key,
                UpdateExpression = "SET stage = :st",
                ConditionExpression = $"shade IN ({string.Join(", ", placeholders)})",
                ExpressionAttributeValues = values,
                ReturnValues = ReturnValue.UPDATED_NEW,
            });
        }

        // The stored value sits in the middle of the list, so the match is not on the first member.
        var applied = await Bump("1", "crimson", "teal", "amber");
        Ensure(
            Py.Equal(applied.Attributes, Item(("stage", N("1")))),
            $"UPDATED_NEW after an admitted IN condition was {Py.Repr(applied.Attributes)}");
        var after = await Stored();
        Ensure(
            Py.Equal(after["stage"], N("1")) && Py.Equal(after["shade"], S("teal")),
            $"item after the admitted update was {Py.Repr(after)}, expected stage 1 and shade 'teal'");

        // Neighbour: every member differs from 'teal' only by case, a prefix or an extension.
        var got = (await Refusal(
            () => Bump("2", "Teal", "tea", "teals"),
            answer => $"the conditional update was accepted but should not be: {answer}")).CodeAndMessage();
        Ensure(Py.Equal(got, ConditionFailed), $"IN over near-miss strings answered {Py.Repr(got)}");
        var unchanged = await Stored();
        Ensure(
            Py.Equal(unchanged["stage"], N("1")),
            $"a refused IN condition still changed stage to {Py.Repr(unchanged.GetValueOrDefault("stage"))}");

        // A single-member list holding the exact value is admitted again.
        await Bump("3", "teal");
        var final = await Stored();
        Ensure(Py.Equal(final["stage"], N("3")), $"single-member IN list left stage at {Py.Repr(final.GetValueOrDefault("stage"))}");
    }
}
