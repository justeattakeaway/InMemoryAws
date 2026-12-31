// Translated from behavioral/sts/check_scoped_credentials_refuse_a_session_token_past_its_size_limit.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
#pragma warning disable CS0618 // The check reads PackedPolicySize, which the SDK marks obsolete.
using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using Amazon.SecurityToken.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;
using IamTag = Amazon.IdentityManagement.Model.Tag;
using StsTag = Amazon.SecurityToken.Model.Tag;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sts;

/// <summary>sts.scoped-credentials-refuse-a-session-token-past-its-size-limit</summary>
[Category("AwsEvaluationSuite")]
public sealed class ScopedCredentialsRefuseASessionTokenPastItsSizeLimit
{
    private const string Check = "scoped-credentials-refuse-a-session-token-past-its-size-limit";
    private const int TokenLimit = 4096;

    private static readonly Regex TooLarge = new(
        @"^Serialized token too large for session\. Token size of (\d+) bytes exceeds the maximum allowed limit of (\d+) bytes\.$",
        RegexOptions.CultureInvariant);

    /// <summary>
    /// A scope-down policy that grows a tagged session's token past 4,096 bytes is refused as
    /// PackedPolicyTooLarge (400) stating both sizes; the same policy on an untagged session is issued.
    /// </summary>
    [Test]
    [DisplayName("sts.scoped-credentials-refuse-a-session-token-past-its-size-limit")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var sts = ctx.Sts;
        var role = FidelityContext.UniqueName("sim2real-behav-scope-size-");

        var roleArn = (await iam.CreateRoleAsync(new CreateRoleRequest
        {
            RoleName = role,
            AssumeRolePolicyDocument = Dumps(new JsonObject
            {
                ["Version"] = "2012-10-17",
                ["Statement"] = new JsonArray(new JsonObject
                {
                    ["Effect"] = "Allow",
                    ["Principal"] = new JsonObject { ["AWS"] = $"arn:aws:iam::{ctx.Account}:root" },
                    ["Action"] = new JsonArray("sts:AssumeRole", "sts:TagSession"),
                }),
            }),
            Tags = [new IamTag { Key = "sim2real", Value = Check }],
        })).Role.Arn;
        ctx.OnCleanup(Teardown(() => iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = role }), "NoSuchEntity"));
        Ensure(roleArn == $"arn:aws:iam::{ctx.Account}:role/{role}", $"role ARN has {roleArn.Length} chars");

        await iam.PutRolePolicyAsync(new PutRolePolicyRequest
        {
            RoleName = role,
            PolicyName = "narrow-own-session",
            PolicyDocument = Dumps(new JsonObject
            {
                ["Version"] = "2012-10-17",
                ["Statement"] = new JsonArray(new JsonObject { ["Effect"] = "Allow", ["Action"] = "sts:GetScopedCredentials", ["Resource"] = "*" }),
            }),
        });
        ctx.OnCleanup(Teardown(
            () => iam.DeleteRolePolicyAsync(new DeleteRolePolicyRequest { RoleName = role, PolicyName = "narrow-own-session" }),
            "NoSuchEntity"));

        var bulky = BulkyPolicy();
        var small = Dumps(new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject { ["Effect"] = "Allow", ["Action"] = "sts:GetCallerIdentity", ["Resource"] = "*" }),
        });

        // An untagged session takes the bulky policy: the policy alone stays inside the limit.
        var plain = (await WhileDenied(
            ctx,
            () => sts.AssumeRoleAsync(new AssumeRoleRequest { RoleArn = roleArn, RoleSessionName = "plain-session-0001" }))).Credentials;
        var plainSts = ctx.StsClient(credentials: plain);
        var plainSize = CheckIssued(
            await WhileDenied(ctx, () => plainSts.GetScopedCredentialsAsync(new GetScopedCredentialsRequest { Policy = bulky })),
            "untagged + bulky");

        // Six long session tags, each a 103-character key and a 256-character digest value.
        var sessionTags = Enumerable.Range(0, 6).Select(i => new StsTag
        {
            Key = $"label-{i:D2}-" + Repeat("t", 94),
            Value = Repeat(S3Fidelity.Sha256Hex(Encoding.ASCII.GetBytes($"value-{i}")), 4),
        }).ToList();
        var tagged = await sts.AssumeRoleAsync(new AssumeRoleRequest { RoleArn = roleArn, RoleSessionName = "tags-session-0001", Tags = sessionTags });
        var packed = tagged.PackedPolicySize;
        Ensure(packed is > 0 and <= 100, $"PackedPolicySize {Py.Repr(packed)}");
        var taggedSts = ctx.StsClient(credentials: tagged.Credentials);

        // The legal neighbours on the tagged session: a small policy, and the same padded to exactly the limit.
        var taggedSize = CheckIssued(await taggedSts.GetScopedCredentialsAsync(new GetScopedCredentialsRequest { Policy = small }), "tagged + small");
        var padded = await taggedSts.GetScopedCredentialsAsync(new GetScopedCredentialsRequest { Policy = small, MinimumSessionTokenSize = TokenLimit });
        Ensure(
            CheckIssued(padded, "tagged + padded") == TokenLimit,
            $"padding to {TokenLimit} gave SessionTokenSize {Py.Repr(padded.SessionTokenSize)}");
        Ensure(padded.SessionTokenUtilization == 100, $"utilization {Py.Repr(padded.SessionTokenUtilization)}");

        var (code, message, status) = await Refused(() => taggedSts.GetScopedCredentialsAsync(new GetScopedCredentialsRequest { Policy = bulky }));
        var sizes = TooLarge.Match(message);
        var stated = sizes.Success ? int.Parse(sizes.Groups[1].Value, CultureInfo.InvariantCulture) : -1;
        var expected = $"Serialized token too large for session. Token size of {stated} bytes exceeds the maximum allowed limit of {TokenLimit} bytes.";
        Ensure(
            (code, message, status) == ("PackedPolicyTooLarge", expected, 400),
            $"the bulky policy on the tagged session gave {Py.Repr(code)} ({status}): {Py.Repr(message)}");
        // The refused token holds both the tags and the bulky policy, so it outgrows either one alone.
        Ensure(
            stated > TokenLimit && stated > Math.Max(plainSize, taggedSize),
            $"refused token of {stated} bytes; untagged + bulky {plainSize}, tagged + small {taggedSize}");

        // The refusal left the tagged session usable for a policy that fits.
        var after = await taggedSts.GetScopedCredentialsAsync(new GetScopedCredentialsRequest { Policy = small });
        Ensure(
            CheckIssued(after, "tagged + small again") == taggedSize,
            $"SessionTokenSize {Py.Repr(after.SessionTokenSize)} after the refusal, {taggedSize} before");
    }

    /// <summary>
    /// Code, message and HTTP status of the error `call` raises; a success fails the check.
    /// </summary>
    private static async Task<(string Code, string Message, int Status)> Refused(Func<Task<GetScopedCredentialsResponse>> call)
    {
        GetScopedCredentialsResponse answer;
        try
        {
            answer = await call();
        }
        catch (AmazonServiceException exc)
        {
            return (exc.ErrorCode, exc.Message, (int)exc.StatusCode);
        }

        throw Fail($"the request was accepted instead of refused: SessionTokenSize {Py.Repr(answer.SessionTokenSize)}");
    }

    /// <summary>
    /// Run `call`, repeating it while IAM still answers AccessDenied for a fresh grant.
    /// </summary>
    private static async Task<T> WhileDenied<T>(FidelityContext ctx, Func<Task<T>> call, int attempts = 8)
    {
        var pause = 1.0;

        foreach (var attempt in Enumerable.Range(0, attempts))
        {
            try
            {
                return await call();
            }
            catch (AmazonServiceException exc)
            {
                var last = attempt == attempts - 1 || ctx.TimeLeftSeconds < pause + 45;

                if (exc.ErrorCode != "AccessDenied" || last)
                {
                    throw;
                }
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(pause));
            pause = Math.Min(pause * 2, 16.0);
        }

        throw Fail("unreachable");
    }

    /// <summary>
    /// A compact scope-down policy just under 2,048 characters of digest-named buckets, which pack poorly.
    /// </summary>
    private static string BulkyPolicy()
    {
        List<string> buckets = [];

        while (true)
        {
            var name = "arn:aws:s3:::" + Py.Head(S3Fidelity.Sha256Hex(Encoding.ASCII.GetBytes($"bucket-{buckets.Count}")), 40);

            if (Policy([.. buckets, name]).Length > 2048)
            {
                break;
            }

            buckets.Add(name);
        }

        return Policy(buckets);

        static string Policy(List<string> buckets) => DumpsCompact(new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject { ["Effect"] = "Allow", ["Action"] = "s3:GetObject", ["Resource"] = ToJson(buckets) }),
        });
    }

    /// <summary>
    /// The issued token's reported size, checked against the token and its utilization percentage.
    /// </summary>
    private static int CheckIssued(GetScopedCredentialsResponse answer, string label)
    {
        var size = answer.SessionTokenSize;
        var token = answer.Credentials.SessionToken;
        Ensure(size == token.Length, $"{label}: SessionTokenSize {Py.Repr(size)} for a {token.Length}-byte token");
        Ensure(size is > 0 and <= TokenLimit, $"{label}: SessionTokenSize {Py.Repr(size)}");
        var util = answer.SessionTokenUtilization;
        Ensure(util == size * 100 / TokenLimit, $"{label}: utilization {Py.Repr(util)} for {size} bytes");
        return size!.Value;
    }
}
