// Translated from behavioral/iam/check_tag_aws_managed_policy_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.IdentityManagement.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.tag-aws-managed-policy-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class TagAwsManagedPolicyRejected
{
    private const string AwsManagedPolicyArn = "arn:aws:iam::aws:policy/ReadOnlyAccess";
    private static readonly string PolicyDoc = Dumps(new JsonObject
    {
        ["Version"] = "2012-10-17",
        ["Statement"] = new JsonArray(new JsonObject { ["Effect"] = "Allow", ["Action"] = "s3:ListBucket", ["Resource"] = "*" }),
    });

    /// <summary>
    /// TagPolicy rejects an AWS managed policy's ARN, which this account does not own and cannot tag; the
    /// identical call on a customer-managed policy this check created succeeds.
    /// </summary>
    [Test]
    [DisplayName("iam.tag-aws-managed-policy-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;

        var (code, message) = await Error(() => iam.TagPolicyAsync(new TagPolicyRequest
        {
            PolicyArn = AwsManagedPolicyArn,
            Tags = [new Tag { Key = "env", Value = "test" }],
        }));
        Ensure(code == "InvalidInput", $"expected InvalidInput, got {code}");
        var expected = "Tags not supported for policies in this domain";
        Ensure(message == expected, $"expected message {Py.Repr(expected)}, got {Py.Repr(message)}");

        // Positive control: the identical call on a customer-managed policy succeeds.
        var policyName = FidelityContext.UniqueName("sim2real-pol-tag-");
        var policyArn = (await iam.CreatePolicyAsync(new CreatePolicyRequest { PolicyName = policyName, PolicyDocument = PolicyDoc })).Policy.Arn;
        ctx.OnCleanup(() => iam.DeletePolicyAsync(new DeletePolicyRequest { PolicyArn = policyArn }));
        await iam.TagPolicyAsync(new TagPolicyRequest { PolicyArn = policyArn, Tags = [new Tag { Key = "env", Value = "test" }] });
        var listed = ((await iam.ListPolicyTagsAsync(new ListPolicyTagsRequest { PolicyArn = policyArn })).Tags ?? []);
        Ensure(Py.Equal(listed, new List<Tag> { new Tag { Key = "env", Value = "test" } }), $"expected the tag to apply, got {Py.Repr(listed)}");
    }

    /// <summary>
    /// Call fn(); return the (code, message) of the ClientError it raises. An unexpected SUCCESS raises,
    /// because an emulator ACCEPTING input real AWS refuses is the strongest signal available.
    /// </summary>
    private static Task<(string Code, string Message)> Error<T>(Func<Task<T>> fn) =>
        IamFidelity.Error(fn, result => $"real AWS rejects tagging an AWS managed policy, but it SUCCEEDED and returned {Py.Repr(result)}");
}
