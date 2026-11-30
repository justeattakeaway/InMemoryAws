// Translated from behavioral/dynamodb/check_ddb_rbp_another_regions_table_arn_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.ResourcePolicyChecks;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.ddb-rbp-another-regions-table-arn-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class DdbRbpAnotherRegionsTableArnRejected
{
    private const string Check = "ddb-rbp-another-regions-table-arn-rejected";

    /// <summary>
    /// A regional endpoint refuses GetResourcePolicy and PutResourcePolicy for a table ARN naming
    /// another region, with the exact ValidationException message; the home endpoint still serves
    /// the untouched policy unchanged.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.ddb-rbp-another-regions-table-arn-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var home = ctx.Dynamo;
        var awayRegion = ctx.Region != "us-east-1" ? "us-east-1" : "us-west-2";
        var away = ctx.DynamoClient(awayRegion);
        var arn = (await MakeTable(ctx, Check, FidelityContext.UniqueName("sim2real-rbp-xr-"))).TableArn;
        var rev = await PutPolicy(home, arn, Doc(ctx, arn, ["dynamodb:GetItem"]));

        var want = ("ValidationException", $"One or more parameter values were invalid: Invalid resource Arn: {arn}");
        var got = await Refusal(() => away.GetResourcePolicyAsync(new GetResourcePolicyRequest { ResourceArn = arn }));
        Ensure(got == want, $"the {awayRegion} endpoint answered {ErrorRepr(got)} for a {ctx.Region} table ARN, expected {ErrorRepr(want)}");
        var put = await Refusal(() => away.PutResourcePolicyAsync(new PutResourcePolicyRequest
        {
            ResourceArn = arn,
            Policy = Dumps(Doc(ctx, arn, ["dynamodb:Query"])),
        }));
        Ensure(put == want, $"a put through the wrong region answered {ErrorRepr(put)}, expected {ErrorRepr(want)}");
        var held = await GetPolicyOrCode(home, arn);
        Ensure(held.IsPolicy && held.RevisionId == rev, $"control: the home endpoint must still serve revision {Py.Repr(rev)}, got {held.Repr()}");
    }
}
