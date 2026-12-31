// Translated from behavioral/sts/check_assume_role_expiration_is_issuance_plus_requested_duration.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.IdentityManagement;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using Amazon.S3;
using Amazon.S3.Model;
using Amazon.SecurityToken.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;
using IamTag = Amazon.IdentityManagement.Model.Tag;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sts;

/// <summary>sts.assume-role-expiration-is-issuance-plus-requested-duration</summary>
[Category("AwsEvaluationSuite")]
public sealed class AssumeRoleExpirationIsIssuancePlusRequestedDuration
{
    // : AssumeRole DurationSeconds floor, and the role's MaxSessionDuration (the ceiling it allows).
    private const int MinDurationS = 900;
    private const int RoleMaxS = 3600;
    // : Client/server skew and request latency on a clock-based bound.
    private const int ToleranceS = 120;
    private const string Succeeded = "<call succeeded>";

    /// <summary>
    /// AssumeRole reports Expiration = issuance (the response's Date) + DurationSeconds within 120 s on
    /// both bounds, at the 900 s floor and at the role's MaxSessionDuration; the session performs the
    /// role-permitted ListBucket, and a duration above MaxSessionDuration is refused. Reference:
    /// https://docs.aws.amazon.com/STS/latest/APIReference/API_AssumeRole.html
    /// </summary>
    [Test]
    [DisplayName("sts.assume-role-expiration-is-issuance-plus-requested-duration")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sts = ctx.Sts;
        var iam = ctx.Iam;
        var s3 = ctx.S3;

        var bucket = FidelityContext.UniqueName("sim2real-behav-sts-");
        var paramsValue = new PutBucketRequest { BucketName = bucket };
        // us-east-1 is S3's default region: CreateBucket rejects it as an explicit LocationConstraint.
        if (ctx.Region != "us-east-1")
        {
            paramsValue.BucketRegionName = ctx.Region;
        }

        await s3.PutBucketAsync(paramsValue);
        ctx.OnCleanup(() => DeleteBucket(s3, bucket));

        var roleName = FidelityContext.UniqueName("sim2real-behav-sts-role-");
        JsonNode? trust = new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject
            {
                ["Effect"] = "Allow",
                ["Principal"] = new JsonObject { ["AWS"] = $"arn:aws:iam::{ctx.Account}:root" },
                ["Action"] = "sts:AssumeRole",
            }),
        };
        var roleArn = (await iam.CreateRoleAsync(new CreateRoleRequest
        {
            RoleName = roleName,
            AssumeRolePolicyDocument = Dumps(trust),
            MaxSessionDuration = RoleMaxS,
            Tags = [new IamTag { Key = "sim2real:managed", Value = "true" }],
        })).Role.Arn;
        ctx.OnCleanup(() => DeleteRole(iam, roleName));
        await iam.PutRolePolicyAsync(new PutRolePolicyRequest
        {
            RoleName = roleName,
            PolicyName = "sim2real-behav-inline",
            PolicyDocument = Dumps(new JsonObject
            {
                ["Version"] = "2012-10-17",
                ["Statement"] = new JsonArray(new JsonObject
                {
                    ["Effect"] = "Allow",
                    ["Action"] = "s3:ListBucket",
                    ["Resource"] = $"arn:aws:s3:::{bucket}",
                }),
            }),
        });

        var clock = new ServerClock(sts);

        async Task<AssumeRoleResponse> Assume(int durationS)
        {
            return await sts.AssumeRoleAsync(new AssumeRoleRequest
            {
                RoleArn = roleArn,
                RoleSessionName = FidelityContext.UniqueName("sim2real-behav-sess-"),
                DurationSeconds = durationS,
            });
        }

        async Task<object?> TryAssume()
        {
            try
            {
                return await Assume(MinDurationS);
            }
            catch (AmazonServiceException exc)
            {
                return exc.ErrorCode;
            }
        }

        // A new role's trust and identity policies propagate over seconds: wait until a session is
        // issued and can perform the granted call before any timed session is minted.
        var warm = await Poll(TryAssume, r => r is AssumeRoleResponse, timeoutS: 240.0, description: "the role became assumable");
        var warmS3 = ctx.S3Client(credentials: ((AssumeRoleResponse)warm!).Credentials);
        await Poll(
            () => ErrorCode(() => warmS3.ListObjectsV2Async(new ListObjectsV2Request { BucketName = bucket, MaxKeys = 1 })),
            c => c == Succeeded,
            timeoutS: 240.0,
            description: "the role's s3:ListBucket grant became effective");

        foreach (var durationS in new[] { MinDurationS, RoleMaxS })
        {
            var resp = await Assume(durationS);
            Ensure(!string.IsNullOrEmpty(clock.Header), "the response carried no Date header, so its server-side instant is unknown");
            var issuedAt = clock.Now;
            var expiration = At(resp.Credentials.Expiration);
            var lifetimeS = (expiration - issuedAt).TotalSeconds;
            Ensure(
                Math.Abs(lifetimeS - durationS) <= ToleranceS,
                $"DurationSeconds={durationS} must yield an Expiration {durationS}s after issuance (within {ToleranceS}s); got {lifetimeS:F0}s (issued {issuedAt.ToString("O", System.Globalization.CultureInfo.InvariantCulture)}, expires {expiration.ToString("O", System.Globalization.CultureInfo.InvariantCulture)})");
            var sessionS3 = ctx.S3Client(credentials: resp.Credentials);
            var listed = await Poll(
                () => ErrorCode(() => sessionS3.ListObjectsV2Async(new ListObjectsV2Request { BucketName = bucket, MaxKeys = 1 })),
                c => c == Succeeded,
                timeoutS: 60.0,
                description: $"the {durationS}s session performed its permitted ListBucket");
            Ensure(listed == Succeeded, listed);
        }

        var refusal = await Refusal(() => Assume(RoleMaxS + 1));
        var expected = ("ValidationError", "The requested DurationSeconds exceeds the MaxSessionDuration set for this role.");
        Ensure(
            refusal == expected,
            $"DurationSeconds={RoleMaxS + 1} on a role with MaxSessionDuration={RoleMaxS}: expected {Py.Repr(expected)}, got {Py.Repr(refusal)}");
    }

    /// <summary>
    /// The error code of a failing call, or `_SUCCEEDED` when it succeeds.
    /// </summary>
    private static async Task<string> ErrorCode(Func<Task> fn)
    {
        try
        {
            await fn();
        }
        catch (AmazonServiceException exc)
        {
            return exc.ErrorCode;
        }

        return Succeeded;
    }

    /// <summary>
    /// The (code, message) of the ClientError `fn` raises; an unexpected success fails.
    /// </summary>
    private static Task<(string Code, string Message)> Refusal(Func<Task> fn) =>
        IamFidelity.Error(fn, "the call succeeded; expected a ClientError");

    /// <summary>
    /// Bounded poll to a condition; raises with the last observation at the deadline.
    /// </summary>
    private static async Task<T> Poll<T>(Func<Task<T>> probe, Func<T, bool> predicate, double timeoutS, string description, double intervalS = 2.0)
    {
        var deadline = FidelityTime.Monotonic() + timeoutS;

        while (true)
        {
            var last = await probe();

            if (predicate(last))
            {
                return last;
            }

            if (FidelityTime.Monotonic() >= deadline)
            {
                throw Fail($"{description} not reached within {timeoutS}s (last: {Py.Repr(last)})");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(intervalS));
        }
    }

    private static async Task DeleteBucket(AmazonS3Client s3, string bucket)
    {
        try
        {
            await s3.DeleteBucketAsync(new DeleteBucketRequest { BucketName = bucket });
        }
        catch (AmazonServiceException exc)
        {
            if (exc.ErrorCode != "NoSuchBucket")
            {
                throw;
            }
        }
    }

    private static async Task DeleteRole(AmazonIdentityManagementServiceClient iam, string roleName)
    {
        foreach (var fn in new Func<Task>[]
        {
            async () => await iam.DeleteRolePolicyAsync(new DeleteRolePolicyRequest { RoleName = roleName, PolicyName = "sim2real-behav-inline" }),
            async () => await iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = roleName }),
        })
        {
            try
            {
                await fn();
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
}
