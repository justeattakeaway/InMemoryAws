// Translated from behavioral/iam/check_tag_policy.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.IdentityManagement;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using Amazon.SecurityToken.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;
using IamTag = Amazon.IdentityManagement.Model.Tag;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.tag-policy</summary>
[Category("AwsEvaluationSuite")]
public sealed class TagPolicy
{
    /// <summary>
    /// TagPolicy persists tags that GetPolicy / ListPolicyTags then reflect exactly; tagging a nonexistent
    /// PolicyArn is rejected NoSuchEntity.
    /// </summary>
    [Test]
    [DisplayName("iam.tag-policy")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var name = FidelityContext.UniqueName("policytag-");
        var policy = (await iam.CreatePolicyAsync(new CreatePolicyRequest
        {
            PolicyName = name,
            PolicyDocument = SimplePolicyDocument(new JsonArray((JsonNode?)"s3:ListBucket")),
        })).Policy;
        var arn = policy.Arn;
        ctx.OnCleanup(() => DeletePolicyFully(iam, arn));

        await iam.TagPolicyAsync(new TagPolicyRequest { PolicyArn = arn, Tags = [new IamTag { Key = "sim2real-k", Value = "v1" }] });
        ctx.OnCleanup(() => iam.UntagPolicyAsync(new UntagPolicyRequest { PolicyArn = arn, TagKeys = ["sim2real-k"] }));

        var tags = ((await iam.ListPolicyTagsAsync(new ListPolicyTagsRequest { PolicyArn = arn })).Tags ?? []);
        Ensure(tags.Any(x => Py.Equal(x, new IamTag { Key = "sim2real-k", Value = "v1" })), $"tag missing: {Py.Repr(tags)}");
        var gotTags = ((await iam.GetPolicyAsync(new GetPolicyRequest { PolicyArn = arn })).Policy.Tags ?? []);
        Ensure(gotTags.Any(x => Py.Equal(x, new IamTag { Key = "sim2real-k", Value = "v1" })), $"GetPolicy omitted the tag: {Py.Repr(gotTags)}");

        var account = (await ctx.Sts.GetCallerIdentityAsync(new GetCallerIdentityRequest())).Account;
        var fakeArn = $"arn:aws:iam::{account}:policy/{FidelityContext.UniqueName("missing-")}";
        var (code, message) = await Error(() => iam.TagPolicyAsync(new TagPolicyRequest
        {
            PolicyArn = fakeArn,
            Tags = [new IamTag { Key = "k", Value = "v" }],
        }));
        Ensure(code == "NoSuchEntity", $"expected NoSuchEntity for a nonexistent PolicyArn, got {code}");
        var expected = $"Policy {fakeArn} was not found.";
        Ensure(message == expected, $"expected message {Py.Repr(expected)}, got {Py.Repr(message)}");
    }

    /// <summary>
    /// Call fn(); return the (code, message) of the ClientError it raises. A success raises.
    /// </summary>
    private static Task<(string Code, string Message)> Error<T>(Func<Task<T>> fn) =>
        IamFidelity.Error(fn, result => $"expected a ClientError, but the call SUCCEEDED and returned {Py.Repr(result)}");

    /// <summary>
    /// A minimal single-statement identity policy document (JSON string).
    /// </summary>
    private static string SimplePolicyDocument(JsonNode? actions, string resource = "*", string effect = "Allow")
    {
        return Dumps(new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject { ["Effect"] = effect, ["Action"] = actions?.DeepClone(), ["Resource"] = resource }),
        });
    }

    /// <summary>
    /// Delete every non-default version of a managed policy, then the policy itself. DeletePolicy fails
    /// DeleteConflict while &gt;1 version remains, so cleanup must delete extra versions first.
    /// </summary>
    private static async Task DeletePolicyFully(AmazonIdentityManagementServiceClient iam, string policyArn)
    {
        List<PolicyVersion> versions = default!;
        try
        {
            versions = ((await iam.ListPolicyVersionsAsync(new ListPolicyVersionsRequest { PolicyArn = policyArn })).Versions ?? []);
        }
        catch (AmazonServiceException exc)
        {
            if (exc.ErrorCode != "NoSuchEntity")
            {
                throw;
            }

            return;
        }

        foreach (var v in versions)
        {
            if (v.IsDefaultVersion != true)
            {
                try
                {
                    await iam.DeletePolicyVersionAsync(new DeletePolicyVersionRequest { PolicyArn = policyArn, VersionId = v.VersionId });
                }
                catch (AmazonServiceException exc)
                {
                    if (exc.ErrorCode != "NoSuchEntity")
                    {
                        throw;
                    }
                }
            }
        }

        try
        {
            await iam.DeletePolicyAsync(new DeletePolicyRequest { PolicyArn = policyArn });
        }
        catch (AmazonServiceException exc)
        {
            if (exc.ErrorCode != "NoSuchEntity")
            {
                throw;
            }
        }
    }
}
