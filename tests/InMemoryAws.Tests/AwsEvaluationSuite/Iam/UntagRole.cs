// Translated from behavioral/iam/check_untag_role.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.IdentityManagement.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.untag-role</summary>
[Category("AwsEvaluationSuite")]
public sealed class UntagRole
{
    private static readonly string MinimalTrustPolicy = Dumps(new JsonObject
    {
        ["Version"] = "2012-10-17",
        ["Statement"] = new JsonArray(new JsonObject
        {
            ["Effect"] = "Allow",
            ["Principal"] = new JsonObject { ["Service"] = "lambda.amazonaws.com" },
            ["Action"] = "sts:AssumeRole",
        }),
    });

    /// <summary>
    /// UntagRole removes a specific tag key.
    /// </summary>
    [Test]
    [DisplayName("iam.untag-role")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var role = FidelityContext.UniqueName("sim2real-behav-role-");
        await iam.CreateRoleAsync(new CreateRoleRequest { RoleName = role, AssumeRolePolicyDocument = MinimalTrustPolicy, Path = "/" });
        ctx.OnCleanup(() => iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = role }));
        await iam.TagRoleAsync(new TagRoleRequest
        {
            RoleName = role,
            Tags = [new Tag { Key = "keep", Value = "yes" }, new Tag { Key = "remove", Value = "no" }],
        });
        await iam.UntagRoleAsync(new UntagRoleRequest { RoleName = role, TagKeys = ["remove"] });
        var resp = await iam.ListRoleTagsAsync(new ListRoleTagsRequest { RoleName = role });
        Dictionary<string, string> remaining = (resp.Tags ?? []).ToDictionary(t => t.Key, t => t.Value);
        Ensure(
            Py.Equal(remaining, new Dictionary<string, string> { ["keep"] = "yes" }),
            $"expected only the untouched tag to survive, got {Py.Repr(remaining)}");
    }
}
