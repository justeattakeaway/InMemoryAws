// Translated from behavioral/sts/check_get_federation_token_session_policy_incomplete_arn_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using Amazon.SecurityToken.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;
using IamTag = Amazon.IdentityManagement.Model.Tag;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sts;

/// <summary>sts.get-federation-token-session-policy-incomplete-arn-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class GetFederationTokenSessionPolicyIncompleteArnRejected
{
    private const string Check = "get-federation-token-session-policy-incomplete-arn-rejected";

    private const string ShortArn = "arn:aws:sqs";
    private const string FullArn = "arn:aws:sqs:*:*:*";

    /// <summary>
    /// A GetFederationToken session policy naming the short ARN arn:aws:sqs is refused with
    /// MalformedPolicyDocument; the same request with arn:aws:sqs:*:*:* vends a federated session.
    /// Reference: https://docs.aws.amazon.com/IAM/latest/UserGuide/reference-arns.html
    /// </summary>
    [Test]
    [DisplayName("sts.get-federation-token-session-policy-incomplete-arn-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var userName = FidelityContext.UniqueName("sim2real-fedarn-");
        var user = (await iam.CreateUserAsync(new CreateUserRequest { UserName = userName, Tags = [new IamTag { Key = "sim2real", Value = Check }] })).User;
        ctx.OnCleanup(Teardown(() => iam.DeleteUserAsync(new DeleteUserRequest { UserName = userName }), "NoSuchEntity"));
        Ensure(
            Py.FullMatch($@"arn:aws[\w-]*:iam::{ctx.Account}:user/{Regex.Escape(userName)}", user.Arn).Success,
            $"CreateUser returned an ARN of unexpected shape: {Py.Repr(user.Arn)}");
        JsonNode? allow = new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject
            {
                ["Effect"] = "Allow",
                ["Action"] = new JsonArray("sts:*", "sqs:GetQueueAttributes"),
                ["Resource"] = "*",
            }),
        };
        await iam.PutUserPolicyAsync(new PutUserPolicyRequest { UserName = userName, PolicyName = "allow", PolicyDocument = Dumps(allow) });
        ctx.OnCleanup(Teardown(
            () => iam.DeleteUserPolicyAsync(new DeleteUserPolicyRequest { UserName = userName, PolicyName = "allow" }),
            "NoSuchEntity"));
        var key = (await iam.CreateAccessKeyAsync(new CreateAccessKeyRequest { UserName = userName })).AccessKey;
        ctx.OnCleanup(Teardown(
            () => iam.DeleteAccessKeyAsync(new DeleteAccessKeyRequest { UserName = userName, AccessKeyId = key.AccessKeyId }),
            "NoSuchEntity"));
        var sts = ctx.StsClient(credentials: new BasicAWSCredentials(key.AccessKeyId, key.SecretAccessKey));
        var who = await OnceAuthenticated(() => sts.GetCallerIdentityAsync(new GetCallerIdentityRequest()), ctx);
        Ensure(who.Arn == user.Arn, $"the new key identifies as {Py.Repr(who.Arn)}");

        // Positive control: the completed six-field form is accepted.
        var granted = await OnceAuthenticated(
            () => sts.GetFederationTokenAsync(new GetFederationTokenRequest { Name = "fed-arn", Policy = Policy(FullArn), DurationSeconds = 900 }),
            ctx,
            codes: ["InvalidClientTokenId", "AccessDenied"]);
        var fedArn = granted.FederatedUser.Arn;
        Ensure(
            fedArn == $"arn:{user.Arn.Split(":").ToList()[1]}:sts::{ctx.Account}:federated-user/fed-arn",
            $"GetFederationToken returned federated user {Py.Repr(fedArn)}");

        // The break: only the session policy resource changes, to the short ARN.
        var got = await Refused(() => sts.GetFederationTokenAsync(new GetFederationTokenRequest
        {
            Name = "fed-arn",
            Policy = Policy(ShortArn),
            DurationSeconds = 900,
        }));
        Ensure(
            got == ("MalformedPolicyDocument", $"The following resources are invalid : {ShortArn}"),
            $"a federation session policy naming {Py.Repr(ShortArn)} answered {Py.Repr(got)}");

        // The identical request with the resource completed is accepted again.
        var again = await sts.GetFederationTokenAsync(new GetFederationTokenRequest
        {
            Name = "fed-arn",
            Policy = Policy(FullArn),
            DurationSeconds = 900,
        });
        Ensure(again.FederatedUser.Arn == fedArn, $"the restored request returned federated user {Py.Repr(again.FederatedUser.Arn)}");
    }

    /// <summary>
    /// `(code, message)` of the refusal `fn` raises; a success raises AssertionError.
    /// </summary>
    private static Task<(string Code, string Message)> Refused<T>(Func<Task<T>> fn) =>
        IamFidelity.Error(fn, got => $"the request was expected to be refused but succeeded: {Py.Repr(got)}");

    /// <summary>
    /// `fn()`, retried while a just-issued key or policy is not yet seen (one of `codes`).
    /// </summary>
    private static async Task<T> OnceAuthenticated<T>(Func<Task<T>> fn, FidelityContext ctx, int attempts = 10, List<string>? codes = null)
    {
        codes ??= ["InvalidClientTokenId"];
        var delay = 1.0;

        foreach (var attempt in Enumerable.Range(0, attempts))
        {
            try
            {
                return await fn();
            }
            catch (AmazonServiceException exc)
            {
                double? left = ctx.TimeLeftSeconds;
                left = left ?? 300.0;

                if (!codes.Contains(exc.ErrorCode) || attempt == attempts - 1 || left < 30)
                {
                    throw;
                }
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(delay));
            delay = Math.Min(delay * 2, 8.0);
        }

        throw Fail("unreachable");
    }

    private static string Policy(string resource)
    {
        return Dumps(new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject { ["Effect"] = "Allow", ["Action"] = "sqs:GetQueueAttributes", ["Resource"] = resource }),
        });
    }
}
