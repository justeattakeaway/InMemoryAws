// Translated from behavioral/sts/check_session_policy_region_condition_rejected_in_one_region_and_permitted_in_another.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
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

/// <summary>sts.session-policy-region-condition-rejected-in-one-region-and-permitted-in-another</summary>
[Category("AwsEvaluationSuite")]
public sealed class SessionPolicyRegionConditionRejectedInOneRegionAndPermittedInAnother
{
    // A fixed second region. Not us-east-1, whose S3 CreateBucket takes no LocationConstraint.
    private const string OtherRegion = "us-east-2";
    // What _error_code returns when the call succeeds: equal to no AWS error code.
    private const string Succeeded = "<call succeeded>";

    /// <summary>
    /// A session whose policy has aws:RequestedRegion writes a bucket in the permitted region and is
    /// AccessDenied in a second region, while a session without the condition reaches both.
    /// </summary>
    [Test]
    [DisplayName("sts.session-policy-region-condition-rejected-in-one-region-and-permitted-in-another")]
    [KnownFidelityGap(FidelityGap.IamEnforcement, "S3 does not apply the caller's IAM policies: a condition on aws:RequestedRegion never refuses PutObject")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);

        var sts = ctx.Sts;
        var iam = ctx.Iam;
        var s3 = ctx.S3;

        // The error code of a failing call, or `_SUCCEEDED` if it succeeded.
        async Task<string> ErrorCode(Func<Task> fn)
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

        // Bounded poll to a condition; raises on deadline miss.
        async Task<T> Poll<T>(Func<Task<T>> probe, Func<T, bool> predicate, double timeoutS, double intervalS = 3.0, string description = "condition")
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
                    throw Fail($"{description} not reached within {timeoutS}s (last observed: {Py.Repr(last)})");
                }

                await FidelityTime.Delay(TimeSpan.FromSeconds(intervalS));
            }
        }

        // Poll until fn() succeeds; IAM/STS propagation is per-replica, so one success is racy.
        async Task<string> PollAllowed<T>(Func<Task<T>> fn, double timeoutS = 240.0, string what = "call")
        {
            return await Poll(() => ErrorCode(fn), c => c == Succeeded, timeoutS, intervalS: 3.0, description: $"{what} became permitted");
        }

        // Poll until fn() fails with exactly `expected`; called only after a positive control.
        async Task<string> PollDenied<T>(Func<Task<T>> fn, string expected, double timeoutS = 180.0, string what = "call")
        {
            return await Poll(
                () => ErrorCode(fn),
                c => c == expected,
                timeoutS,
                intervalS: 3.0,
                description: $"{what} became refused with {expected}");
        }

        async Task WaitCredsActive(Credentials creds)
        {
            // GetCallerIdentity needs no permissions, so it is the one safe liveness probe for a
            // session whose permissions are deliberately narrow.
            var probe = ctx.StsClient(credentials: creds);
            await Poll(
                () => ErrorCode(() => probe.GetCallerIdentityAsync(new GetCallerIdentityRequest())),
                c => c == Succeeded,
                timeoutS: 180.0,
                intervalS: 2.0,
                description: "temporary credentials became active");
        }

        List<IamTag> TagsKv(string scenario)
        {
            return [new IamTag { Key = "sim2real:managed", Value = "true" }, new IamTag { Key = "sim2real", Value = scenario }];
        }

        var account = (await sts.GetCallerIdentityAsync(new GetCallerIdentityRequest())).Account;

        JsonNode? TrustRoot()
        {
            return new JsonObject
            {
                ["Version"] = "2012-10-17",
                ["Statement"] = new JsonArray(new JsonObject
                {
                    ["Effect"] = "Allow",
                    ["Principal"] = new JsonObject { ["AWS"] = $"arn:aws:iam::{account}:root" },
                    ["Action"] = new JsonArray((JsonNode?)"sts:AssumeRole"),
                }),
            };
        }

        JsonNode? Allow(JsonNode? actions, JsonNode? resource = null)
        {
            return new JsonObject
            {
                ["Version"] = "2012-10-17",
                ["Statement"] = new JsonArray(new JsonObject { ["Effect"] = "Allow", ["Action"] = actions?.DeepClone(), ["Resource"] = resource ?? "*" }),
            };
        }

        async Task DropRole(string roleName)
        {
            // Attached managed policies, inline policies AND a permissions boundary all block
            // delete_role, so all three come off first; then poll to actual disappearance.
            await foreach (var page in iam.Paginators.ListAttachedRolePolicies(new ListAttachedRolePoliciesRequest { RoleName = roleName }).Responses)
            {
                foreach (var pol in (page.AttachedPolicies ?? []))
                {
                    await iam.DetachRolePolicyAsync(new DetachRolePolicyRequest { RoleName = roleName, PolicyArn = pol.PolicyArn });
                }
            }

            await foreach (var page in iam.Paginators.ListRolePolicies(new ListRolePoliciesRequest { RoleName = roleName }).Responses)
            {
                foreach (var pname in (page.PolicyNames ?? []))
                {
                    await iam.DeleteRolePolicyAsync(new DeleteRolePolicyRequest { RoleName = roleName, PolicyName = pname });
                }
            }

            if ((await iam.GetRoleAsync(new GetRoleRequest { RoleName = roleName })).Role.PermissionsBoundary is not null)
            {
                await iam.DeleteRolePermissionsBoundaryAsync(new DeleteRolePermissionsBoundaryRequest { RoleName = roleName });
            }

            await iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = roleName });
            await Poll(
                () => ErrorCode(() => iam.GetRoleAsync(new GetRoleRequest { RoleName = roleName })),
                c => c == "NoSuchEntity",
                timeoutS: 90.0,
                intervalS: 2.0,
                description: $"role {roleName} disappeared");
        }

        async Task DropBucket(string bucket, AmazonS3Client? client = null)
        {
            var c = client ?? s3;

            await foreach (var page in c.Paginators.ListObjectsV2(new ListObjectsV2Request { BucketName = bucket }).Responses)
            {
                foreach (var obj in (page.S3Objects ?? []))
                {
                    await c.DeleteObjectAsync(new DeleteObjectRequest { BucketName = bucket, Key = obj.Key });
                }
            }

            await c.DeleteBucketAsync(new DeleteBucketRequest { BucketName = bucket });
            await Poll(
                () => ErrorCode(() => c.HeadBucketAsync(new HeadBucketRequest { BucketName = bucket })),
                code => code is "404" or "NoSuchBucket",
                timeoutS: 90.0,
                intervalS: 2.0,
                description: $"bucket {bucket} disappeared");
        }

        async Task<string> NewBucket(string scenario, AmazonS3Client? client = null, string? region = null)
        {
            var c = client ?? s3;
            var bucket = FidelityContext.UniqueName("sim2real-behav-sts-");
            var paramsValue = new PutBucketRequest { BucketName = bucket };
            var targetRegion = region ?? ctx.Region;

            if (!string.IsNullOrEmpty(targetRegion) && targetRegion != "us-east-1")
            {
                paramsValue.BucketRegionName = targetRegion;
            }

            await c.PutBucketAsync(paramsValue);
            ctx.OnCleanup(() => DropBucket(bucket, c));
            // Tagged so tag-based cleanup can find a bucket outside ctx.region.
            await c.PutBucketTaggingAsync(new PutBucketTaggingRequest { BucketName = bucket, TagSet = S3Tags(TagsKv(scenario)) });
            return bucket;
        }

        // The AssumeRole response on success, or the error code string on failure.
        async Task<object?> TryAssume(AmazonSecurityTokenServiceClient client, string roleArn, AssumeRoleRequest kw)
        {
            try
            {
                return await client.AssumeRoleAsync(
                    With(kw, r =>
                    {
                        r.RoleArn = roleArn;
                        r.RoleSessionName = FidelityContext.UniqueName("sim2real-behav-sess-");
                    }));
            }
            catch (AmazonServiceException exc)
            {
                return exc.ErrorCode;
            }
        }

        async Task<object?> WaitAssumable(AmazonSecurityTokenServiceClient client, string roleArn, AssumeRoleRequest kw)
        {
            // The first AssumeRole against a new role fails for seconds while the trust policy
            // propagates; this positive control precedes any negative assertion.
            return await Poll(
                () => TryAssume(client, roleArn, kw),
                r => r is AssumeRoleResponse,
                timeoutS: 240.0,
                intervalS: 3.0,
                description: $"role {roleArn} became assumable");
        }

        var scenario = "sts-session-policy-requested-region";
        var payload = "regionally-scoped"u8.ToArray();
        var homeKey = "region-home-write";
        var awayKey = "region-away-denied-write";
        var controlKey = "region-away-control-write";

        Ensure(
            ctx.Region != OtherRegion,
            $"the runner's region is {Py.Repr(ctx.Region)}, which is this check's designated SECOND region; the two must differ or the condition cannot discriminate anything");

        var awayS3Owner = ctx.S3Client(region: OtherRegion);
        var homeBucket = await NewBucket(scenario);
        var awayBucket = await NewBucket(scenario, awayS3Owner, OtherRegion);

        var homeRegionReported = (await s3.GetBucketLocationAsync(new GetBucketLocationRequest { BucketName = homeBucket })).Location?.Value ?? "us-east-1";
        var awayRegionReported = (await awayS3Owner.GetBucketLocationAsync(new GetBucketLocationRequest { BucketName = awayBucket })).Location?.Value ?? "us-east-1";
        Ensure(
            homeRegionReported == ctx.Region,
            $"the home bucket is not in {Py.Repr(ctx.Region)}: GetBucketLocation reports {Py.Repr(homeRegionReported)}");
        Ensure(
            awayRegionReported == OtherRegion,
            $"the away bucket is not in {Py.Repr(OtherRegion)}: GetBucketLocation reports {Py.Repr(awayRegionReported)}");

        List<string> arns = 
        [
            $"arn:aws:s3:::{homeBucket}",
            $"arn:aws:s3:::{homeBucket}/*",
            $"arn:aws:s3:::{awayBucket}",
            $"arn:aws:s3:::{awayBucket}/*",
        ];

        var roleName = FidelityContext.UniqueName("sim2real-behav-sts-role-");
        var roleArn = (await iam.CreateRoleAsync(new CreateRoleRequest
        {
            RoleName = roleName,
            AssumeRolePolicyDocument = Dumps(TrustRoot()),
            MaxSessionDuration = 3600,
            Tags = TagsKv(scenario),
        })).Role.Arn;
        ctx.OnCleanup(() => DropRole(roleName));
        // The ROLE allows s3:* on BOTH buckets in BOTH regions, so no denial below can come from it.
        await iam.PutRolePolicyAsync(new PutRolePolicyRequest
        {
            RoleName = roleName,
            PolicyName = "sim2real-behav-inline",
            PolicyDocument = Dumps(Allow(new JsonArray((JsonNode?)"s3:*"), ToJson(arns))),
        });

        // Break exactly one thing: a session policy that allows the same s3:* ONLY when the request's
        // region is ctx.region.
        JsonNode? regionScopedPolicy = new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject
            {
                ["Effect"] = "Allow",
                ["Action"] = new JsonArray((JsonNode?)"s3:*"),
                ["Resource"] = ToJson(arns),
                ["Condition"] = new JsonObject { ["StringEquals"] = new JsonObject { ["aws:RequestedRegion"] = ctx.Region } },
            }),
        };

        var session = await WaitAssumable(sts, roleArn, new AssumeRoleRequest { Policy = Dumps(regionScopedPolicy) });
        await WaitCredsActive(((AssumeRoleResponse)session!).Credentials);
        var home = ctx.S3Client(credentials: ((AssumeRoleResponse)session!).Credentials);
        var away = ctx.S3Client(region: OtherRegion, credentials: ((AssumeRoleResponse)session!).Credentials);

        // Both legs are the same session, so the divergence below is about the request.
        var homeIdent = await ctx.StsClient(
            credentials: ((AssumeRoleResponse)session!).Credentials).GetCallerIdentityAsync(new GetCallerIdentityRequest());
        var awayIdent = await ctx.StsClient(
            region: OtherRegion,
            credentials: ((AssumeRoleResponse)session!).Credentials).GetCallerIdentityAsync(new GetCallerIdentityRequest());
        Ensure(
            homeIdent.UserId == awayIdent.UserId,
            $"both attempts must be made by the SAME session or the comparison is meaningless; the two region-pinned clients report {Py.Repr(homeIdent.UserId)} and {Py.Repr(awayIdent.UserId)}");

        // The permitted region round-trips real bytes; this also waits out propagation.
        await PollAllowed(
            () => home.PutObjectAsync(new PutObjectRequest { BucketName = homeBucket, Key = homeKey, InputStream = new MemoryStream(payload) }),
            what: $"s3:PutObject inside the permitted region {ctx.Region}");
        var homeBody = await S3Fidelity.GetBytes(home, homeBucket, homeKey);
        Ensure(Py.Equal(homeBody, payload), $"the permitted-region round-trip failed: read back {Py.Repr(homeBody)} instead of {Py.Repr(payload)}");

        var awayCode = await PollDenied(
            () => away.PutObjectAsync(new PutObjectRequest { BucketName = awayBucket, Key = awayKey, InputStream = new MemoryStream(payload) }),
            "AccessDenied",
            what: $"s3:PutObject in {OtherRegion}, outside aws:RequestedRegion");
        Ensure(
            awayCode == "AccessDenied",
            $"a request whose region is not {Py.Repr(ctx.Region)} must be refused by the session policy's aws:RequestedRegion condition; got {Py.Repr(awayCode)} against a bucket in {OtherRegion}");

        // Effect absent, observed with the bucket owner's identity in the away region.
        var awayHeadCode = await ErrorCode(() => awayS3Owner.GetObjectMetadataAsync(new GetObjectMetadataRequest
        {
            BucketName = awayBucket,
            Key = awayKey,
        }));
        Ensure(
            awayHeadCode == "404",
            $"the denied cross-region PutObject left an object behind at {Py.Repr(awayKey)}: HeadObject by the bucket owner in {OtherRegion} returned {Py.Repr(awayHeadCode)} instead of 404");

        // Control: the same role with no session policy reaches the second region, so the denial
        // came from the condition and not from the away bucket, region, or role.
        var controlSession = await WaitAssumable(sts, roleArn, new AssumeRoleRequest());
        await WaitCredsActive(((AssumeRoleResponse)controlSession!).Credentials);
        var controlAway = ctx.S3Client(region: OtherRegion, credentials: ((AssumeRoleResponse)controlSession!).Credentials);
        await PollAllowed(
            () => controlAway.PutObjectAsync(new PutObjectRequest
            {
                BucketName = awayBucket,
                Key = controlKey,
                InputStream = new MemoryStream(payload),
            }),
            what: $"control session s3:PutObject in {OtherRegion} with no session policy");
        var controlBody = await S3Fidelity.GetBytes(controlAway, awayBucket, controlKey);
        Ensure(
            Py.Equal(controlBody, payload),
            $"positive control: without the session policy the bucket in {OtherRegion} must be writable and readable by the same role; read back {Py.Repr(controlBody)}");

        // The region-scoped session still works at home, so the session did not go stale.
        var stillHome = await S3Fidelity.GetBytes(home, homeBucket, homeKey);
        Ensure(
            Py.Equal(stillHome, payload),
            $"after the away denial the region-scoped session must still work in its permitted region; got {Py.Repr(stillHome)}");
    }
}
