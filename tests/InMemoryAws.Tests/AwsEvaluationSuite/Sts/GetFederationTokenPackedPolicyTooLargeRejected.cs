// Translated from behavioral/sts/check_get_federation_token_packed_policy_too_large_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using Amazon.SecurityToken.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;
using IamTag = Amazon.IdentityManagement.Model.Tag;
using StsTag = Amazon.SecurityToken.Model.Tag;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sts;

/// <summary>sts.get-federation-token-packed-policy-too-large-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class GetFederationTokenPackedPolicyTooLargeRejected
{
    private const string Check = "get-federation-token-packed-policy-too-large-rejected";

    /// <summary>
    /// GetFederationToken with 50 maximum-size session tags, each within its own limit, fails with
    /// PackedPolicyTooLarge and the documented message around the server-computed token size (4096-byte
    /// limit), after the same call with one small tag returns credentials.
    /// </summary>
    [Test]
    [DisplayName("sts.get-federation-token-packed-policy-too-large-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);

        var (userCreds, _) = await IamUserCreds(
            ctx,
            new JsonObject
            {
                ["Version"] = "2012-10-17",
                ["Statement"] = new JsonArray(new JsonObject
                {
                    ["Effect"] = "Allow",
                    ["Action"] = new JsonArray("sts:GetFederationToken", "sts:TagSession"),
                    ["Resource"] = "*",
                }),
            });
        var sts = ctx.StsClient(credentials: userCreds);

        static Task<(string Code, string Message)> ErrorCode<T>(Func<Task<T>> fn) =>
            IamFidelity.Error(fn, result => $"expected a rejection, but the call succeeded: {Py.Repr(result)}");

        var control = await sts.GetFederationTokenAsync(new GetFederationTokenRequest
        {
            Name = Py.Head(FidelityContext.UniqueName("sim2real-behav-fed-"), 32),
            DurationSeconds = 900,
            Tags = [new StsTag { Key = "Team", Value = "engineering" }],
        });
        Ensure(!string.IsNullOrEmpty(control.Credentials.AccessKeyId), Py.Repr(control));

        // Tags rather than Policy (capped at 2048 chars, so ValidationError first) or AssumeRole
        // (authorization precedes packing). 50 tags, 128-char keys and 256-char values are each the
        // documented maximum, so only the packed-size budget is exceeded.
        var hugeTags = Enumerable.Range(0, 50).Select(i => new StsTag
        {
            Key = Py.Head($"k{i:D2}{new string('a', 124)}", 128),
            Value = new string('v', 256),
        }).ToList();
        var (code, message) = await ErrorCode(() => sts.GetFederationTokenAsync(new GetFederationTokenRequest
        {
            Name = Py.Head(FidelityContext.UniqueName("sim2real-behav-fed-"), 32),
            DurationSeconds = 900,
            Tags = hugeTags,
        }));
        Ensure(code == "PackedPolicyTooLarge", $"expected PackedPolicyTooLarge, got {code}");
        // The token size is computed server-side from the whole session, so match around it.
        Ensure(
            message.StartsWith("Serialized token too large for session. Token size of ", StringComparison.Ordinal) && message.EndsWith(" bytes exceeds the maximum allowed limit of 4096 bytes.", StringComparison.Ordinal),
            message);
    }

    /// <summary>
    /// A fresh IAM user's long-term access key (`creds` for ctx.client) and the user's ARN. GetSessionToken
    /// and GetFederationToken take an IAM user's long-term credentials, so the check signs them with a user
    /// of its own instead of the runner's identity.
    /// </summary>
    private static async Task<(AWSCredentials, string)> IamUserCreds(FidelityContext ctx, JsonNode? policy = null)
    {
        var iam = ctx.Iam;
        var userName = FidelityContext.UniqueName("sim2real-behav-stsuser-");
        var user = (await iam.CreateUserAsync(new CreateUserRequest { UserName = userName, Tags = [new IamTag { Key = "sim2real", Value = Check }] })).User;
        ctx.OnCleanup(() => iam.DeleteUserAsync(new DeleteUserRequest { UserName = userName }));

        if (policy is not null)
        {
            await iam.PutUserPolicyAsync(new PutUserPolicyRequest
            {
                UserName = userName,
                PolicyName = "sim2real-behav-sts",
                PolicyDocument = Dumps(policy),
            });
            ctx.OnCleanup(() => iam.DeleteUserPolicyAsync(new DeleteUserPolicyRequest { UserName = userName, PolicyName = "sim2real-behav-sts" }));
        }

        var key = (await iam.CreateAccessKeyAsync(new CreateAccessKeyRequest { UserName = userName })).AccessKey;
        var keyId = key.AccessKeyId;
        ctx.OnCleanup(() => iam.DeleteAccessKeyAsync(new DeleteAccessKeyRequest { UserName = userName, AccessKeyId = keyId }));
        var creds = new BasicAWSCredentials(keyId, key.SecretAccessKey);
        // A new access key is eventually consistent: poll until STS accepts it.
        var probe = ctx.StsClient(credentials: creds);
        double? left = ctx.TimeLeftSeconds;
        var deadline = FidelityTime.Monotonic() + (left is null ? 60.0 : Math.Min(60.0, Math.Max(left!.Value - 30.0, 0.0)));

        while (true)
        {
            try
            {
                await probe.GetCallerIdentityAsync(new GetCallerIdentityRequest());
                return (creds, user.Arn);
            }
            catch (AmazonServiceException exc)
            {
                var code = exc.ErrorCode;

                if (FidelityTime.Monotonic() >= deadline)
                {
                    throw new FidelityAssertionException($"the new IAM user's access key never authenticated: {Py.Repr(code)}", exc);
                }
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(2.0));
        }
    }
}
