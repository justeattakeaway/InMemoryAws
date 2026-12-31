// Translated from behavioral/sts/check_get_federation_token_malformed_policy_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using Amazon.SecurityToken.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;
using IamTag = Amazon.IdentityManagement.Model.Tag;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sts;

/// <summary>sts.get-federation-token-malformed-policy-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class GetFederationTokenMalformedPolicyRejected
{
    private const string Check = "get-federation-token-malformed-policy-rejected";

    /// <summary>
    /// GetFederationToken must reject a syntactically-invalid session Policy, on an account that can
    /// otherwise call it -- so the rejection is attributable to the malformed JSON and not to the account
    /// or credentials being unable to call GetFederationToken at all.
    /// </summary>
    [Test]
    [DisplayName("sts.get-federation-token-malformed-policy-rejected")]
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
                    ["Action"] = new JsonArray((JsonNode?)"sts:GetFederationToken"),
                    ["Resource"] = "*",
                }),
            });
        var sts = ctx.StsClient(credentials: userCreds);

        static Task<(string Code, string Message)> Error<T>(Func<Task<T>> fn) =>
            IamFidelity.Error(fn, result => $"expected a rejection, but the call succeeded with {Py.Repr(result)}");

        // Positive control: the same call shape with a syntactically valid policy succeeds.
        var validPolicy = Dumps(new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject { ["Effect"] = "Allow", ["Action"] = "sts:GetCallerIdentity", ["Resource"] = "*" }),
        });
        var control = await sts.GetFederationTokenAsync(new GetFederationTokenRequest
        {
            Name = FidelityContext.UniqueName("sim2real-behav-fed-"),
            Policy = validPolicy,
            DurationSeconds = 900,
        });
        Ensure(!string.IsNullOrEmpty(control.Credentials.SessionToken), Py.Repr(control));

        var (code, message) = await Error(() => sts.GetFederationTokenAsync(new GetFederationTokenRequest
        {
            Name = FidelityContext.UniqueName("sim2real-behav-fed-"),
            Policy = "{not valid json",
            DurationSeconds = 900,
        }));
        Ensure(code == "MalformedPolicyDocument", $"expected MalformedPolicyDocument, got {code}");
        Ensure(
            message == "Unexpected IOException: Unexpected character ('n' (code 110)): was expecting double-quote to start field name\n at [Source: REDACTED (`StreamReadFeature.INCLUDE_SOURCE_IN_LOCATION` disabled); line: 1, column: 2]",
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
