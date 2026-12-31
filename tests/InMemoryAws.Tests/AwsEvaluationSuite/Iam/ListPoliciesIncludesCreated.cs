// Translated from behavioral/iam/check_list_policies_includes_created.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.IdentityManagement.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.list-policies-includes-created</summary>
[Category("AwsEvaluationSuite")]
public sealed class ListPoliciesIncludesCreated
{
    private static readonly string MinimalPolicyDocument = Dumps(new JsonObject
    {
        ["Version"] = "2012-10-17",
        ["Statement"] = new JsonArray(new JsonObject
        {
            ["Effect"] = "Allow",
            ["Action"] = "iam:GetUser",
            ["Resource"] = "arn:aws:iam::*:user/sim2real-behav-*",
        }),
    });

    /// <summary>
    /// ListPolicies(Scope=Local) includes a policy we just created.
    /// </summary>
    [Test]
    [DisplayName("iam.list-policies-includes-created")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var arn = (await iam.CreatePolicyAsync(new CreatePolicyRequest
        {
            PolicyName = FidelityContext.UniqueName("sim2real-behav-pol-"),
            PolicyDocument = MinimalPolicyDocument,
            Path = "/",
        })).Policy.Arn;
        ctx.OnCleanup(() => iam.DeletePolicyAsync(new DeletePolicyRequest { PolicyArn = arn }));
        var paginator = iam;
        var found = false;

        await foreach (var page in paginator.Paginators.ListPolicies(new ListPoliciesRequest { Scope = "Local" }).Responses)
        {
            foreach (var pol in (page.Policies ?? []))
            {
                if (pol.Arn == arn)
                {
                    found = true;
                    break;
                }
            }

            if (found)
            {
                break;
            }
        }

        Ensure(found, $"Policy {arn} not found in ListPolicies");
    }
}
