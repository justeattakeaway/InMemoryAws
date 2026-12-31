// Translated from behavioral/iam/check_create_get_policy.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.IdentityManagement.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.create-get-policy</summary>
[Category("AwsEvaluationSuite")]
public sealed class CreateGetPolicy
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
    /// CreatePolicy -&gt; GetPolicy returns consistent metadata.
    /// </summary>
    [Test]
    [DisplayName("iam.create-get-policy")]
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
        var resp = await iam.GetPolicyAsync(new GetPolicyRequest { PolicyArn = arn });
        var policy = resp.Policy;
        Ensure(policy.Arn == arn, $"expected Arn {arn}, got {policy.Arn}");
        Ensure(policy.DefaultVersionId == "v1", $"expected DefaultVersionId v1, got {policy.DefaultVersionId}");
        Ensure(policy.AttachmentCount == 0, $"expected AttachmentCount 0, got {policy.AttachmentCount!.Value}");
        Ensure(policy.IsAttachable!.Value == true, $"expected IsAttachable True, got {Py.Repr(policy.IsAttachable)}");
    }
}
