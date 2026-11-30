// Translated from behavioral/dynamodb/check_ddb_rbp_describe_table_omits_the_attached_policy.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.ResourcePolicyChecks;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.ddb-rbp-describe-table-omits-the-attached-policy</summary>
[Category("AwsEvaluationSuite")]
public sealed class DdbRbpDescribeTableOmitsTheAttachedPolicy
{
    private const string Check = "ddb-rbp-describe-table-omits-the-attached-policy";

    /// <summary>
    /// DescribeTable never reports an attached resource policy; only GetResourcePolicy does.
    /// A SEPARATION between two calls on one table: an emulator that folds a ResourcePolicy key
    /// into DescribeTable has changed the shape a describe-only caller sees.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.ddb-rbp-describe-table-omits-the-attached-policy")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var name = FidelityContext.UniqueName("sim2real-rbp-dsc-");
        var created = await MakeTable(ctx, Check, name);
        var arn = created.TableArn;
        // The .NET SDK's TableDescription has no member for a policy, so the check reads DescribeTable's
        // raw answer for any key containing "olicy", as the Python reads boto3's dict.
        var keys = await DescribeKeys(ctx, name);
        Ensure(!keys.Contains("ResourcePolicy"), $"DescribeTable before any policy reports a ResourcePolicy key: {Py.Repr(keys)}");
        var rev = await PutPolicy(ddb, arn, Doc(ctx, arn, ["dynamodb:GetItem"]));
        var got = await GetPolicyOrCode(ddb, arn);
        Ensure(got.IsPolicy && got.RevisionId == rev, $"control: GetResourcePolicy must serve revision {Py.Repr(rev)}, got {got.Repr()}");
        var desc = (await ddb.DescribeTableAsync(created.TableName)).Table;
        var leaked = (await DescribeKeys(ctx, created.TableName)).Where(k => k.Contains("olicy", StringComparison.Ordinal)).ToList();
        Ensure(
            leaked.Count == 0,
            $"DescribeTable on a table WITH a resource policy reports policy keys {Py.Repr(leaked)}; real " +
            "AWS serves the policy only through GetResourcePolicy");
        Ensure(desc.TableArn == arn, $"DescribeTable reports {Py.Repr(desc.TableArn)}, not {Py.Repr(arn)}");
    }

    /// <summary><c>sorted(ddb.describe_table(TableName=name)["Table"])</c>: the keys of the raw answer's Table.</summary>
    private static async Task<List<string>> DescribeKeys(FidelityContext ctx, string name)
    {
        var raw = await ctx.DynamoDbRaw("DescribeTable", $"{{\"TableName\": \"{name}\"}}");
        return [.. raw.Json!.Value.GetProperty("Table").EnumerateObject().Select(p => p.Name).Order(StringComparer.Ordinal)];
    }
}
