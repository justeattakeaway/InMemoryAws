// Translated from behavioral/sts/check_session_token_without_mfa_is_refused_by_a_deny_put_on_its_user_after_issuance.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Net;
using System.Text.Json.Nodes;
using Amazon.IdentityManagement;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using Amazon.S3;
using Amazon.S3.Model;
using Amazon.SecurityToken;
using Amazon.SecurityToken.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;
using IamTag = Amazon.IdentityManagement.Model.Tag;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sts;

/// <summary>sts.session-token-without-mfa-is-refused-by-a-deny-put-on-its-user-after-issuance</summary>
[Category("AwsEvaluationSuite")]
public sealed class SessionTokenWithoutMfaIsRefusedByADenyPutOnItsUserAfterIssuance
{
    private const string Check = "session-token-without-mfa-is-refused-by-a-deny-put-on-its-user-after-issuance";

    private const int SessionS = 900;
    private static readonly string[] Propagation = ["AccessDenied", "InvalidClientTokenId"];
    private const string AllowPolicy = "list-buckets";
    private const string DenyPolicy = "deny-list-buckets";

    /// <summary>
    /// A GetSessionToken session minted without SerialNumber or TokenCode carries its IAM user's live
    /// permissions: a Deny put on the user after issuance refuses the session as it refuses the user's own
    /// key, while a twin user's session minted alongside it, with no Deny, is still served. Reference:
    /// https://docs.aws.amazon.com/IAM/latest/UserGuide/id_credentials_mfa_sample-code.html Reference:
    /// https://docs.aws.amazon.com/STS/latest/APIReference/API_GetSessionToken.html
    /// </summary>
    [Test]
    [DisplayName("sts.session-token-without-mfa-is-refused-by-a-deny-put-on-its-user-after-issuance")]
    [KnownFidelityGap(FidelityGap.IamEnforcement, "S3 does not apply the caller's IAM policies: a Deny on its user never refuses a session's ListBuckets")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var denied = await UserWithSession(ctx, iam, "deny");
        var twin = await UserWithSession(ctx, iam, "twin");

        foreach (var (label, user) in new[] { ("denied", denied), ("twin", twin) })
        {
            var listed = await UntilServed(
                ctx,
                () => user.SessionS3.ListBucketsAsync(new ListBucketsRequest()),
                $"ListBuckets with the {label} session");
            // The .NET SDK answers null for an empty list of buckets, so the status stands in for "Buckets" in listed.
            Ensure(
                listed.HttpStatusCode == HttpStatusCode.OK && !string.IsNullOrEmpty(listed.Owner.Id),
                $"ListBuckets with the {label} session answered without Buckets or Owner");
        }

        JsonNode? deny = new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject { ["Effect"] = "Deny", ["Action"] = "s3:ListAllMyBuckets", ["Resource"] = "*" }),
        };
        await iam.PutUserPolicyAsync(new PutUserPolicyRequest { UserName = denied.Name, PolicyName = DenyPolicy, PolicyDocument = Dumps(deny) });
        ctx.OnCleanup(() => Ignore(
            () => iam.DeleteUserPolicyAsync(new DeleteUserPolicyRequest { UserName = denied.Name, PolicyName = DenyPolicy }),
            "NoSuchEntity"));

        var expected = ("AccessDenied", $"User: {denied.Arn} is not authorized to perform: s3:ListAllMyBuckets with an explicit deny in an identity-based policy");
        var gotSession = await UntilRefused(
            ctx,
            () => denied.SessionS3.ListBucketsAsync(new ListBucketsRequest()),
            "ListBuckets with the session");
        Ensure(gotSession == expected, $"session refusal {Py.Repr(gotSession)}, expected {Py.Repr(expected)}");
        var gotKey = await Refusal(() => denied.KeyS3.ListBucketsAsync(new ListBucketsRequest()));
        Ensure(gotKey == expected, $"long-term key refusal {Py.Repr(gotKey)}, expected {Py.Repr(expected)}");

        var names = new HashSet<string>();
        await foreach (var page in iam.Paginators.ListUserPolicies(new ListUserPoliciesRequest { UserName = denied.Name }).Responses)
        {
            foreach (var name in (page.PolicyNames ?? []))
            {
                names.Add(name);
            }
        }

        Ensure(
            names.SetEquals([AllowPolicy, DenyPolicy]),
            $"the user's inline policies read back as {Py.Repr(names.Order(StringComparer.Ordinal).ToList())}");
        var still = await denied.Session.GetCallerIdentityAsync(new GetCallerIdentityRequest());
        Ensure(still.Arn == denied.Arn, "the refused session no longer authenticates as its user");

        var served = await twin.SessionS3.ListBucketsAsync(new ListBucketsRequest());
        Ensure(served.HttpStatusCode == HttpStatusCode.OK && !string.IsNullOrEmpty(served.Owner.Id), "the twin session lost ListBuckets");
        var twinKey = await twin.KeyS3.ListBucketsAsync(new ListBucketsRequest());
        Ensure(twinKey.Owner.Id == served.Owner.Id, "the twin's key and session name other owners");
    }

    private static AmazonS3Client S3KeyClient(FidelityContext ctx, string accessKeyId, string secret, string? token = null)
    {
        return ctx.S3Client(credentials: token is null ? new BasicAWSCredentials(accessKeyId, secret) : new SessionAWSCredentials(accessKeyId, secret, token));
    }

    private static AmazonSecurityTokenServiceClient StsKeyClient(FidelityContext ctx, string accessKeyId, string secret, string? token = null)
    {
        return ctx.StsClient(credentials: token is null ? new BasicAWSCredentials(accessKeyId, secret) : new SessionAWSCredentials(accessKeyId, secret, token));
    }

    private static double Budget(FidelityContext ctx, double capS)
    {
        double? left = ctx.TimeLeftSeconds;
        return left is null ? capS : Math.Max(5.0, Math.Min(capS, left!.Value - 60.0));
    }

    /// <summary>
    /// Call `fn` until it succeeds; AccessDenied and InvalidClientTokenId are IAM propagation.
    /// </summary>
    private static async Task<T> UntilServed<T>(FidelityContext ctx, Func<Task<T>> fn, string what, double capS = 120.0)
    {
        var deadline = FidelityTime.Monotonic() + Budget(ctx, capS);
        var delay = 1.0;

        while (true)
        {
            try
            {
                return await fn();
            }
            catch (AmazonServiceException exc)
            {
                if (!Propagation.Contains(exc.ErrorCode) || FidelityTime.Monotonic() > deadline)
                {
                    throw new FidelityAssertionException($"{exc.ErrorCode}: {exc.Message} ({what} was never served)", exc);
                }
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(delay));
            delay = Math.Min(delay * 2, 2.0);
        }
    }

    /// <summary>
    /// Call `fn` until a policy change makes it AccessDenied; any other error raises.
    /// </summary>
    private static async Task<(string, string)> UntilRefused(FidelityContext ctx, Func<Task> fn, string what, double capS = 120.0)
    {
        var deadline = FidelityTime.Monotonic() + Budget(ctx, capS);

        while (true)
        {
            try
            {
                await fn();
            }
            catch (AmazonServiceException exc)
            {
                if (exc.ErrorCode == "AccessDenied")
                {
                    return (exc.ErrorCode, exc.Message);
                }

                throw;
            }

            if (FidelityTime.Monotonic() > deadline)
            {
                throw Fail($"{what} was still served after the user's Deny was put");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(1.0));
        }
    }

    /// <summary>
    /// (code, message) of the ClientError `fn` raises; a success raises AssertionError.
    /// </summary>
    private static Task<(string Code, string Message)> Refusal<T>(Func<Task<T>> fn) =>
        IamFidelity.Error(fn, result => $"the call was expected to be refused but returned {Py.Repr(result)}");

    /// <summary>
    /// An IAM user allowed s3:ListAllMyBuckets, its own access key, and a GetSessionToken session minted
    /// from that key without SerialNumber or TokenCode.
    /// </summary>
    private static async Task<(string Name, string Arn, AmazonSecurityTokenServiceClient Session, AmazonS3Client SessionS3, AmazonS3Client KeyS3)> UserWithSession(FidelityContext ctx, AmazonIdentityManagementServiceClient iam, string label)
    {
        var userName = FidelityContext.UniqueName($"sim2real-behav-gst-{label}-");
        var userArn = (await iam.CreateUserAsync(new CreateUserRequest
        {
            UserName = userName,
            Tags = [new IamTag { Key = "sim2real", Value = Check }],
        })).User.Arn;
        ctx.OnCleanup(() => Ignore(() => iam.DeleteUserAsync(new DeleteUserRequest { UserName = userName }), "NoSuchEntity"));

        JsonNode? allow = new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject { ["Effect"] = "Allow", ["Action"] = "s3:ListAllMyBuckets", ["Resource"] = "*" }),
        };
        await iam.PutUserPolicyAsync(new PutUserPolicyRequest { UserName = userName, PolicyName = AllowPolicy, PolicyDocument = Dumps(allow) });
        ctx.OnCleanup(() => Ignore(
            () => iam.DeleteUserPolicyAsync(new DeleteUserPolicyRequest { UserName = userName, PolicyName = AllowPolicy }),
            "NoSuchEntity"));

        var key = (await iam.CreateAccessKeyAsync(new CreateAccessKeyRequest { UserName = userName })).AccessKey;
        var keyId = key.AccessKeyId;
        ctx.OnCleanup(() => Ignore(
            () => iam.DeleteAccessKeyAsync(new DeleteAccessKeyRequest { UserName = userName, AccessKeyId = keyId }),
            "NoSuchEntity"));
        var longTerm = StsKeyClient(ctx, keyId, key.SecretAccessKey);

        var issued = await UntilServed(
            ctx,
            () => longTerm.GetSessionTokenAsync(new GetSessionTokenRequest { DurationSeconds = SessionS }),
            $"GetSessionToken with the {label} user's new key");
        var creds = issued.Credentials;
        Ensure(creds.AccessKeyId != keyId, $"the {label} session reuses the long-term access key id");
        var session = StsKeyClient(ctx, creds.AccessKeyId, creds.SecretAccessKey, creds.SessionToken);
        var who = await UntilServed(
            ctx,
            () => session.GetCallerIdentityAsync(new GetCallerIdentityRequest()),
            $"GetCallerIdentity with the {label} session");
        Ensure(who.Arn == userArn, $"the {label} session authenticates as {Py.Repr(who.Arn)}, not its user");
        return (
            userName,
            userArn,
            session,
            S3KeyClient(ctx, creds.AccessKeyId, creds.SecretAccessKey, creds.SessionToken),
            S3KeyClient(ctx, keyId, key.SecretAccessKey));
    }
}
