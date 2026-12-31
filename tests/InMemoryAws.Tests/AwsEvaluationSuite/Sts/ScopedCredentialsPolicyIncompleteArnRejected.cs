// Translated from behavioral/sts/check_scoped_credentials_policy_incomplete_arn_rejected.py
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

/// <summary>sts.scoped-credentials-policy-incomplete-arn-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class ScopedCredentialsPolicyIncompleteArnRejected
{
    private const string Check = "scoped-credentials-policy-incomplete-arn-rejected";

    private const string ShortArn = "arn:aws:sqs";
    private const string FullArn = "arn:aws:sqs:*:*:*";

    /// <summary>
    /// A GetScopedCredentials scope-down policy naming the short ARN arn:aws:sqs is refused with
    /// MalformedPolicyDocument; the same request with arn:aws:sqs:*:*:* returns scoped credentials.
    /// Reference: https://docs.aws.amazon.com/IAM/latest/UserGuide/reference-arns.html
    /// </summary>
    [Test]
    [DisplayName("sts.scoped-credentials-policy-incomplete-arn-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var userName = FidelityContext.UniqueName("sim2real-scopearn-");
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

        Credentials issued = (await OnceAuthenticated(
            () => sts.GetSessionTokenAsync(new GetSessionTokenRequest { DurationSeconds = 3600 }),
            ctx)).Credentials;
        var session = ctx.StsClient(credentials: issued);
        await OnceAuthenticated(() => session.GetCallerIdentityAsync(new GetCallerIdentityRequest()), ctx);

        // Positive control: the completed six-field form is accepted.
        var scoped = await OnceAuthenticated(
            () => session.GetScopedCredentialsAsync(new GetScopedCredentialsRequest { Policy = Policy(FullArn), DurationSeconds = 900 }),
            ctx,
            code: "AccessDenied");
        var scopedKey = scoped.Credentials.AccessKeyId;
        Ensure(
            Py.FullMatch(@"ASIA[A-Z0-9]{12,124}", scopedKey).Success,
            $"GetScopedCredentials returned an access key id of unexpected shape: {Py.Repr(Py.Head(scopedKey, 4))}");
        Ensure(
            await ScopedIdentity(ctx, scoped.Credentials) == user.Arn,
            "the scoped credentials do not identify as the user that minted the session");

        // The break: only the scope-down policy resource changes, to the short ARN.
        var got = await Refused(() => session.GetScopedCredentialsAsync(new GetScopedCredentialsRequest
        {
            Policy = Policy(ShortArn),
            DurationSeconds = 900,
        }));
        Ensure(
            got == ("MalformedPolicyDocument", $"The following resources are invalid : {ShortArn}"),
            $"a scope-down policy naming {Py.Repr(ShortArn)} answered {Py.Repr(got)}");

        // The identical request with the resource completed is accepted again.
        var again = await session.GetScopedCredentialsAsync(new GetScopedCredentialsRequest { Policy = Policy(FullArn), DurationSeconds = 900 });
        var againKey = again.Credentials.AccessKeyId;
        Ensure(
            Py.FullMatch(@"ASIA[A-Z0-9]{12,124}", againKey).Success,
            $"the restored GetScopedCredentials returned an access key id of unexpected shape: {Py.Repr(Py.Head(againKey, 4))}");
        Ensure(
            await ScopedIdentity(ctx, again.Credentials) == user.Arn,
            "the restored scoped credentials do not identify as the user that minted the session");
        Ensure(againKey != scopedKey, "a second GetScopedCredentials call handed back the first call's access key");
    }

    /// <summary>
    /// `(code, message)` of the refusal `fn` raises; a success raises AssertionError.
    /// </summary>
    private static Task<(string Code, string Message)> Refused<T>(Func<Task<T>> fn) =>
        IamFidelity.Error(fn, got => $"the request was expected to be refused but succeeded: {Py.Repr(got)}");

    /// <summary>
    /// `fn()`, retried while a just-issued key or policy is not yet seen (`code`).
    /// </summary>
    private static async Task<T> OnceAuthenticated<T>(Func<Task<T>> fn, FidelityContext ctx, int attempts = 10, string code = "InvalidClientTokenId")
    {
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

                if (exc.ErrorCode != code || attempt == attempts - 1 || left < 30)
                {
                    throw;
                }
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(delay));
            delay = Math.Min(delay * 2, 8.0);
        }

        throw Fail("unreachable");
    }

    /// <summary>
    /// The caller ARN GetCallerIdentity reports when signed with scoped `creds`.
    /// </summary>
    private static async Task<string> ScopedIdentity(FidelityContext ctx, Credentials creds)
    {
        var client = ctx.StsClient(credentials: creds);
        return (await OnceAuthenticated(() => client.GetCallerIdentityAsync(new GetCallerIdentityRequest()), ctx)).Arn;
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
