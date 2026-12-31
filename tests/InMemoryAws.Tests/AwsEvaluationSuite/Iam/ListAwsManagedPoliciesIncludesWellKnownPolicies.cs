// Translated from behavioral/iam/check_list_aws_managed_policies_includes_well_known_policies.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.IdentityManagement.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.list-aws-managed-policies-includes-well-known-policies</summary>
[Category("AwsEvaluationSuite")]
public sealed class ListAwsManagedPoliciesIncludesWellKnownPolicies
{
    private static readonly HashSet<string> ExpectedNames = new HashSet<string>
    {
        "AdministratorAccess",
        "ReadOnlyAccess",
        "AWSLambdaBasicExecutionRole",
    };

    /// <summary>
    /// ListPolicies(Scope=AWS), paginated to exhaustion, repeats no policy across pages and includes a few
    /// well-known policies, each under its AWS-owned ARN; catalog size is not graded. Reference:
    /// https://docs.aws.amazon.com/IAM/latest/APIReference/API_ListPolicies.html
    /// </summary>
    [Test]
    [DisplayName("iam.list-aws-managed-policies-includes-well-known-policies")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;

        List<string> arns = [];
        var byName = new Dictionary<string, string>();

        await foreach (var page in iam.Paginators.ListPolicies(new ListPoliciesRequest { Scope = "AWS" }).Responses)
        {
            foreach (var policy in (page.Policies ?? []))
            {
                arns.Add(policy.Arn);
                byName[policy.PolicyName] = policy.Arn;
            }
        }

        List<string> repeated = (arns.Where(a => arns.Count(x => x == a) > 1).ToHashSet()).Order(StringComparer.Ordinal).ToList();
        Ensure(repeated.Count == 0, $"pagination returned {repeated.Count} policies twice: {Py.Repr(repeated.Take(10).ToList())}");
        var missing = ExpectedNames.Except(byName.Keys.ToHashSet()).ToHashSet();
        Ensure(missing.Count == 0, $"expected catalog to include {Py.Repr(ExpectedNames)}, missing {Py.Repr(missing)}");

        foreach (var name in ExpectedNames.Order(StringComparer.Ordinal).ToList())
        {
            var arn = byName[name];
            Ensure(
                arn.StartsWith("arn:aws:iam::aws:policy/", StringComparison.Ordinal) && arn.EndsWith("/" + name, StringComparison.Ordinal),
                $"{name} is listed under {Py.Repr(arn)}, not an AWS-owned policy ARN");
        }
    }
}
