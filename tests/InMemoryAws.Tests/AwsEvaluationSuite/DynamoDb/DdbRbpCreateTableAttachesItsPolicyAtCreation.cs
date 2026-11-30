// Translated from behavioral/dynamodb/check_ddb_rbp_create_table_attaches_its_policy_at_creation.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.ResourcePolicyChecks;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.ddb-rbp-create-table-attaches-its-policy-at-creation</summary>
[Category("AwsEvaluationSuite")]
public sealed class DdbRbpCreateTableAttachesItsPolicyAtCreation
{
    private const string Check = "ddb-rbp-create-table-attaches-its-policy-at-creation";

    /// <summary>
    /// A ResourcePolicy passed to CreateTable is attached by the time the table is ACTIVE, naming
    /// an ARN that does not exist yet; a sibling table created without one has none.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.ddb-rbp-create-table-attaches-its-policy-at-creation")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var tok = FidelityContext.UniqueName("sim2real-rbp-cr-");
        var name = $"{tok}-withpolicy";
        var arn = $"arn:aws:dynamodb:{ctx.Region}:{ctx.Account}:table/{name}";
        var doc = Doc(ctx, arn, ["dynamodb:GetItem", "dynamodb:PutItem"]);
        var created = await MakeTable(ctx, Check, name, extra: r => r.ResourcePolicy = Dumps(doc));
        var plain = await MakeTable(ctx, Check, $"{tok}-nopolicy");
        Ensure(created.TableArn == arn, $"the table's ARN is {Py.Repr(created.TableArn)}, not the {Py.Repr(arn)} its policy names");

        var clock = FidelityTime.StartNew();
        var got = await GetPolicyOrCode(ddb, arn);
        while (!got.IsPolicy && clock.Elapsed.TotalSeconds < SettleDeadlineSeconds)
        {
            await FidelityTime.Delay(TimeSpan.FromSeconds(1));
            got = await GetPolicyOrCode(ddb, arn);
        }

        Ensure(got.IsPolicy, $"the policy passed to CreateTable is not served by GetResourcePolicy: {got.Repr()}");
        Ensure(
            SameMeaning(got.Document, doc),
            $"the create-time policy is stored as {Py.Repr(got.Policy)}, expected {Py.Repr(Repr(doc))}");
        var other = await Refusal(() => ddb.GetResourcePolicyAsync(new GetResourcePolicyRequest { ResourceArn = plain.TableArn }));
        var expected = ("PolicyNotFoundException", $"Resource-based policy not found for the provided ResourceArn: {plain.TableArn}");
        Ensure(other == expected, $"the twin created WITHOUT a policy answers {ErrorRepr(other)}, expected {ErrorRepr(expected)}");
    }
}
