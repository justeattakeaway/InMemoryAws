// Translated from behavioral/iam/check_untag_policy.py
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

/// <summary>iam.untag-policy</summary>
[Category("AwsEvaluationSuite")]
public sealed class UntagPolicy
{
    /// <summary>
    /// UntagPolicy removes only the named keys; a nonexistent PolicyArn is rejected NoSuchEntity, and a
    /// zero-permission user's UntagPolicy is AccessDenied and leaves the tag in place.
    /// </summary>
    [Test]
    [DisplayName("iam.untag-policy")]
    [KnownFidelityGap(FidelityGap.Other, "the check expects the denial without the pointer to its authorization details, which the suite's other IAM checks expect and the cloud sends")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var name = FidelityContext.UniqueName("policyuntag-");
        var policy = (await iam.CreatePolicyAsync(new CreatePolicyRequest
        {
            PolicyName = name,
            PolicyDocument = SimplePolicyDocument(new JsonArray((JsonNode?)"s3:ListBucket")),
        })).Policy;
        var arn = policy.Arn;
        ctx.OnCleanup(() => DeletePolicyFully(iam, arn));
        await iam.TagPolicyAsync(new TagPolicyRequest
        {
            PolicyArn = arn,
            Tags = [new IamTag { Key = "sim2real-keep", Value = "v1" }, new IamTag { Key = "sim2real-drop", Value = "v2" }],
        });

        await iam.UntagPolicyAsync(new UntagPolicyRequest { PolicyArn = arn, TagKeys = ["sim2real-drop"] });
        var tags = ((await iam.ListPolicyTagsAsync(new ListPolicyTagsRequest { PolicyArn = arn })).Tags ?? []);
        Ensure(tags.Any(x => Py.Equal(x, new IamTag { Key = "sim2real-keep", Value = "v1" })), $"untouched tag lost: {Py.Repr(tags)}");
        Ensure(!(tags.Any(t => t.Key == "sim2real-drop")), $"targeted tag survived: {Py.Repr(tags)}");

        await iam.UntagPolicyAsync(new UntagPolicyRequest { PolicyArn = arn, TagKeys = ["sim2real-keep"] });
        var tagsAfter = ((await iam.ListPolicyTagsAsync(new ListPolicyTagsRequest { PolicyArn = arn })).Tags ?? []);
        Ensure(Py.Equal(tagsAfter, Array.Empty<object>()), $"expected no tags remaining, got {Py.Repr(tagsAfter)}");

        var account = (await ctx.Sts.GetCallerIdentityAsync(new GetCallerIdentityRequest())).Account;
        var fakeArn = $"arn:aws:iam::{account}:policy/{FidelityContext.UniqueName("missing-")}";
        var (code, message) = await Error(() => iam.UntagPolicyAsync(new UntagPolicyRequest { PolicyArn = fakeArn, TagKeys = ["k"] }));
        Ensure(code == "NoSuchEntity", $"expected NoSuchEntity for a nonexistent PolicyArn, got {code}");
        var expected = $"Policy {fakeArn} was not found.";
        Ensure(message == expected, $"expected message {Py.Repr(expected)}, got {Py.Repr(message)}");

        await iam.TagPolicyAsync(new TagPolicyRequest { PolicyArn = arn, Tags = [new IamTag { Key = "sim2real-final", Value = "v3" }] });
        var (unpriv, unprivName) = await UnprivilegedClient(ctx);
        var (code2, message2) = await ErrorOncePropagated(
            () => unpriv.UntagPolicyAsync(new UntagPolicyRequest { PolicyArn = arn, TagKeys = ["sim2real-final"] }),
            BudgetS(ctx, 90.0));
        Ensure(code2 == "AccessDenied", $"expected AccessDenied for a zero-permission caller, got {code2}");
        var expected2 = $"User: arn:aws:iam::{account}:user/{unprivName} is not authorized to perform: iam:UntagPolicy on resource: policy {arn} because no identity-based policy allows the iam:UntagPolicy action";
        Ensure(message2 == expected2, $"expected message {Py.Repr(expected2)}, got {Py.Repr(message2)}");
        var tagsDenied = ((await iam.ListPolicyTagsAsync(new ListPolicyTagsRequest { PolicyArn = arn })).Tags ?? []);
        Ensure(
            tagsDenied.Any(x => Py.Equal(x, new IamTag { Key = "sim2real-final", Value = "v3" })),
            $"denied caller's untag mutated the policy anyway: {Py.Repr(tagsDenied)}");
    }

    /// <summary>
    /// A poll's timeout, bounded by the runner's remaining time so the poll fails with its own message.
    /// </summary>
    private static double BudgetS(FidelityContext ctx, double capS)
    {
        double? left = ctx.TimeLeftSeconds;
        return Math.Max(1.0, Math.Min(capS, (left ?? capS) - 5.0));
    }

    /// <summary>
    /// The (Code, Message) of the ClientError fn() raises; an unexpected success fails the check.
    /// </summary>
    private static Task<(string Code, string Message)> Error<T>(Func<Task<T>> fn) =>
        IamFidelity.Error(fn, result => $"expected this call to be rejected, but it SUCCEEDED and returned {Py.Repr(result)}");

    private static string SimplePolicyDocument(JsonNode? actions, string resource = "*", string effect = "Allow")
    {
        return Dumps(new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject { ["Effect"] = effect, ["Action"] = actions?.DeepClone(), ["Resource"] = resource }),
        });
    }

    /// <summary>
    /// Delete non-default versions, then the policy (DeletePolicy fails while &gt;1 remain).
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

    /// <summary>
    /// (IAM client, user name) for a new zero-permission user with an access key.
    /// </summary>
    private static async Task<(AmazonIdentityManagementServiceClient, string)> UnprivilegedClient(FidelityContext ctx)
    {
        var iam = ctx.Iam;
        var userName = FidelityContext.UniqueName("nopriv-");
        await iam.CreateUserAsync(new CreateUserRequest { UserName = userName });

        async Task Cleanup()
        {
            try
            {
                foreach (var k in ((await iam.ListAccessKeysAsync(new ListAccessKeysRequest { UserName = userName })).AccessKeyMetadata ?? []))
                {
                    await iam.DeleteAccessKeyAsync(new DeleteAccessKeyRequest { UserName = userName, AccessKeyId = k.AccessKeyId });
                }
            }
            catch (AmazonServiceException exc)
            {
                if (exc.ErrorCode != "NoSuchEntity")
                {
                    throw;
                }
            }

            try
            {
                await iam.DeleteUserAsync(new DeleteUserRequest { UserName = userName });
            }
            catch (AmazonServiceException exc)
            {
                if (exc.ErrorCode != "NoSuchEntity")
                {
                    throw;
                }
            }
        }

        ctx.OnCleanup(Cleanup);
        var created = (await iam.CreateAccessKeyAsync(new CreateAccessKeyRequest { UserName = userName })).AccessKey;
        var creds = new BasicAWSCredentials(created.AccessKeyId, created.SecretAccessKey);
        return (ctx.IamClient(credentials: creds), userName);
    }

    /// <summary>
    /// `_error(fn)`, retried while the new access key is still propagating; raises on timeout.
    /// </summary>
    private static async Task<(string, string)> ErrorOncePropagated<T>(Func<Task<T>> fn, double timeoutS = 90, int intervalS = 3)
    {
        var deadline = FidelityTime.Monotonic() + timeoutS;
        var got = await Error(fn);

        while (got.Item1 is "InvalidClientTokenId" or "InvalidAccessKeyId")
        {
            if (FidelityTime.Monotonic() >= deadline)
            {
                throw Fail(
                    $"unprivileged access key not recognized by iam within {timeoutS}s (still {Py.Repr(got.Item1)}); cannot distinguish AccessDenied from unpropagated credentials");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(intervalS));
            got = await Error(fn);
        }

        return got;
    }
}
