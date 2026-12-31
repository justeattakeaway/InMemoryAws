// Translated from behavioral/sts/check_assume_role_packed_policy_too_large_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
#pragma warning disable CS0618 // The check reads PackedPolicySize, which the SDK marks obsolete.
using System.Text.Json.Nodes;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using Amazon.SecurityToken;
using Amazon.SecurityToken.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;
using StsTag = Amazon.SecurityToken.Model.Tag;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sts;

/// <summary>sts.assume-role-packed-policy-too-large-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class AssumeRolePackedPolicyTooLargeRejected
{
    /// <summary>
    /// AssumeRole with 50 maximal session tags fails PackedPolicyTooLarge with the documented message
    /// around the server-computed token size, while one small session tag succeeds with ASIA credentials
    /// and a PackedPolicySize under 100.
    /// </summary>
    [Test]
    [DisplayName("sts.assume-role-packed-policy-too-large-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var sts = ctx.Sts;
        var accountId = (await sts.GetCallerIdentityAsync(new GetCallerIdentityRequest())).Account;

        var roleName = FidelityContext.UniqueName("sim2real-behav-packedpol-");
        JsonNode? trustPolicy = new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject
            {
                ["Effect"] = "Allow",
                ["Principal"] = new JsonObject { ["AWS"] = $"arn:aws:iam::{accountId}:root" },
                ["Action"] = new JsonArray("sts:AssumeRole", "sts:TagSession"),
            }),
        };
        var roleArn = (await iam.CreateRoleAsync(new CreateRoleRequest { RoleName = roleName, AssumeRolePolicyDocument = Dumps(trustPolicy) })).Role.Arn;
        ctx.OnCleanup(() => iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = roleName }));

        // The inline `Policy` plaintext has its OWN hard 2048-character limit (enforced as a
        // plain ValidationError before the packed-size check ever runs), so oversizing the
        // Policy string doesn't reach PackedPolicyTooLarge. Session tags are the reliable way
        // to blow the *packed* (compressed-binary) size limit while staying under every raw
        // plaintext field limit: up to 50 tags, each with a 128-char key and a 256-char value
        // (all within their own individual limits), pack down to well over the combined quota.
        var hugeTags = Enumerable.Range(0, 50).Select(i => new StsTag
        {
            Key = $"T{i:D3}" + (new string('k', 124)),
            Value = new string('v', 256),
        }).ToList();
        List<StsTag> smallTags = [new StsTag { Key = "Team", Value = "engineering" }];

        async Task<AssumeRoleResponse> AttemptOversized()
        {
            return await sts.AssumeRoleAsync(new AssumeRoleRequest
            {
                RoleArn = roleArn,
                RoleSessionName = "oversized-tags-session",
                Tags = hugeTags,
            });
        }

        // Same trust-propagation window as the positive control below: the trust statement
        // (sts:AssumeRole + sts:TagSession for root) can take a few seconds to become
        // effective, during which even a request that SHOULD hit PackedPolicyTooLarge will
        // transiently see AccessDenied first. Poll past that window rather than treat the
        // very first attempt as authoritative.
        var (code, message) = await WaitForErrorCode(AttemptOversized, expectedCode: "PackedPolicyTooLarge", transientCode: "AccessDenied");
        Ensure(code == "PackedPolicyTooLarge", code ?? "");
        // The token size is computed server-side from the whole session, so match around it.
        Ensure(
            message.StartsWith("Serialized token too large for session. Token size of ", StringComparison.Ordinal) && message.EndsWith(" bytes exceeds the maximum allowed limit of 4096 bytes.", StringComparison.Ordinal),
            message);

        // Positive control: same role, same trust, a tiny session tag set -> succeeds and
        // issues usable credentials, proving the rejection above was about packed size, not
        // the role/trust or the Tags mechanism itself.
        var controlResp = await WaitForAssumeRole(
            sts,
            new AssumeRoleRequest { RoleArn = roleArn, RoleSessionName = "small-tags-session", Tags = smallTags });
        var controlCreds = controlResp.Credentials;
        Ensure(
            controlCreds.AccessKeyId.StartsWith("ASIA", StringComparison.Ordinal),
            $"expected an ASIA-prefixed temporary AccessKeyId, got {Py.Repr(controlCreds.AccessKeyId)}");
        Ensure(!string.IsNullOrEmpty(controlCreds.SecretAccessKey), "SecretAccessKey must be populated");
        Ensure(!string.IsNullOrEmpty(controlCreds.SessionToken), "SessionToken must be populated");
        // Independent side-channel: AWS's own report of the packed size corroborates that the
        // control really is small, not just that the call happened not to error.
        Ensure(
            controlResp.PackedPolicySize!.Value < 100,
            $"the small-tags control's own reported PackedPolicySize was {controlResp.PackedPolicySize!.Value}, expected well under the 100% limit");
    }

    private static async Task<(string?, string)> WaitForErrorCode<T>(Func<Task<T>> fn, string expectedCode, string transientCode, double timeoutS = 30.0, double intervalS = 2.0)
    {
        var deadline = FidelityTime.Monotonic() + timeoutS;
        string? lastCode = null;

        while (FidelityTime.Monotonic() < deadline)
        {
            T result = default!;
            var succeeded1 = false;
            try
            {
                result = await fn();
                succeeded1 = true;
            }
            catch (AmazonServiceException err)
            {
                var code = err.ErrorCode;
                lastCode = code;

                if (code == expectedCode || code != transientCode)
                {
                    return (code, err.Message);
                }

                await FidelityTime.Delay(TimeSpan.FromSeconds(intervalS));
            }

            if (succeeded1)
            {
                // An over-permissive target accepting the oversized-tags call is the strongest signal
                // available.
                throw Fail($"expected the call to fail with {Py.Repr(expectedCode)}, but it SUCCEEDED and returned {Py.Repr(result)}");
            }
        }

        throw Fail($"never observed a stable error code within {timeoutS}s; last saw {Py.Repr(lastCode)}, expected {Py.Repr(expectedCode)}");
    }

    private static async Task<AssumeRoleResponse> WaitForAssumeRole(AmazonSecurityTokenServiceClient stsClient, AssumeRoleRequest kwargs, double timeoutS = 30.0, double intervalS = 2.0)
    {
        var deadline = FidelityTime.Monotonic() + timeoutS;
        AmazonServiceException? lastErr = null;

        while (FidelityTime.Monotonic() < deadline)
        {
            try
            {
                return await stsClient.AssumeRoleAsync(kwargs);
            }
            catch (AmazonServiceException err)
            {
                if (err.ErrorCode != "AccessDenied")
                {
                    throw;
                }

                lastErr = err;
                await FidelityTime.Delay(TimeSpan.FromSeconds(intervalS));
            }
        }

        throw Fail($"assume_role never became permitted within {timeoutS}s: {lastErr?.Message}");
    }
}
