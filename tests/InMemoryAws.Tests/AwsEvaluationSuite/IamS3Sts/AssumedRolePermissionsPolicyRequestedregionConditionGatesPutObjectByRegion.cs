// Translated from behavioral/iam__s3__sts/check_assumed_role_permissions_policy_requestedregion_condition_gates_put_object_by_region.py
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

namespace InMemoryAws.Tests.AwsEvaluationSuite.IamS3Sts;

/// <summary>iam__s3__sts.assumed-role-permissions-policy-requestedregion-condition-gates-put-object-by-region</summary>
[Category("AwsEvaluationSuite")]
public sealed class AssumedRolePermissionsPolicyRequestedregionConditionGatesPutObjectByRegion
{
    private const string Succeeded = "<succeeded>";

    /// <summary>
    /// An aws:RequestedRegion condition in a role's own policy is evaluated per request: one session's
    /// PutObject succeeds in the permitted region and fails with AccessDenied and its exact message in
    /// another; an unconditional policy reaches both.
    /// </summary>
    [Test]
    [DisplayName("iam__s3__sts.assumed-role-permissions-policy-requestedregion-condition-gates-put-object-by-region")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var s3 = ctx.S3;
        var sts = ctx.Sts;
        var otherRegion = OtherRegion(ctx.Region);

        async Task<string> Outcome(Func<Task> fn)
        {
            try
            {
                await fn();
            }
            catch (AmazonServiceException exc)
            {
                // boto3 reports a HEAD's 404, which has no body, by its status.
                return exc.ErrorCode == "NotFound" ? "404" : exc.ErrorCode;
            }

            return Succeeded;
        }

        // `(code, message)` of the refusal, or `_SUCCEEDED`.
        async Task<(string, string)> Error(Func<Task> fn)
        {
            try
            {
                await fn();
            }
            catch (AmazonServiceException exc)
            {
                var err = exc;
                return (err.ErrorCode, err.Message);
            }

            return (Succeeded, "");
        }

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

        async Task<string> PollAllowed(Func<Task<PutObjectResponse>> fn, double timeoutS = 240.0, string what = "call")
        {
            return await Poll(() => Outcome(fn), c => c == Succeeded, timeoutS, intervalS: 3.0, description: $"{what} became permitted");
        }

        async Task<string> PollDenied(Func<Task<PutObjectResponse>> fn, string expected, double timeoutS = 180.0, string what = "call")
        {
            return await Poll(() => Outcome(fn), c => c == expected, timeoutS, intervalS: 3.0, description: $"{what} became refused with {expected}");
        }

        async Task WaitCredsActive(Credentials creds)
        {
            var probe = ctx.StsClient(credentials: creds);
            await Poll(
                () => Outcome(() => probe.GetCallerIdentityAsync(new GetCallerIdentityRequest())),
                c => c == Succeeded,
                timeoutS: 180.0,
                intervalS: 2.0,
                description: "temporary credentials became active");
        }

        List<IamTag> TagsKv(string scenario)
        {
            return [new IamTag { Key = "sim2real:managed", Value = "true" }, new IamTag { Key = "sim2real", Value = scenario }];
        }

        JsonNode? Allow(JsonNode? actions, JsonNode? resource, JsonNode? condition = null)
        {
            JsonNode? stmt = new JsonObject { ["Effect"] = "Allow", ["Action"] = actions?.DeepClone(), ["Resource"] = resource?.DeepClone() };

            if (Truthy(condition))
            {
                stmt!["Condition"] = condition?.DeepClone();
            }

            return new JsonObject { ["Version"] = "2012-10-17", ["Statement"] = new JsonArray((JsonNode?)stmt?.DeepClone()) };
        }

        async Task DropRole(string roleName)
        {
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

            await iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = roleName });
            await Poll(
                () => Outcome(() => iam.GetRoleAsync(new GetRoleRequest { RoleName = roleName })),
                c => c == "NoSuchEntity",
                timeoutS: 90.0,
                intervalS: 2.0,
                description: $"role {roleName} disappeared");
        }

        async Task DropBucket(string bucket, AmazonS3Client client)
        {
            await foreach (var page in client.Paginators.ListObjectsV2(new ListObjectsV2Request { BucketName = bucket }).Responses)
            {
                foreach (var obj in (page.S3Objects ?? []))
                {
                    await client.DeleteObjectAsync(new DeleteObjectRequest { BucketName = bucket, Key = obj.Key });
                }
            }

            await client.DeleteBucketAsync(new DeleteBucketRequest { BucketName = bucket });
            await Poll(
                () => Outcome(() => client.HeadBucketAsync(new HeadBucketRequest { BucketName = bucket })),
                code => code is "404" or "NoSuchBucket",
                timeoutS: 90.0,
                intervalS: 2.0,
                description: $"bucket {bucket} disappeared");
        }

        async Task<string> NewBucket(string scenario, AmazonS3Client client, string region)
        {
            var bucket = FidelityContext.UniqueName("sim2real-xsvc-reqreg-");
            var paramsValue = new PutBucketRequest { BucketName = bucket };

            if (region != "us-east-1")
            {
                paramsValue.BucketRegionName = region;
            }

            await client.PutBucketAsync(paramsValue);
            ctx.OnCleanup(() => DropBucket(bucket, client));
            await client.PutBucketTaggingAsync(new PutBucketTaggingRequest { BucketName = bucket, TagSet = S3Tags(TagsKv(scenario)) });
            return bucket;
        }

        // The AssumeRole response on success, or the error CODE string on failure.
        async Task<object?> TryAssume(AmazonSecurityTokenServiceClient client, string roleArn, string sessionName, AssumeRoleRequest kw)
        {
            try
            {
                return await client.AssumeRoleAsync(
                    With(kw, r =>
                    {
                        r.RoleArn = roleArn;
                        r.RoleSessionName = sessionName;
                    }));
            }
            catch (AmazonServiceException exc)
            {
                return exc.ErrorCode;
            }
        }

        async Task<object?> WaitAssumable(AmazonSecurityTokenServiceClient client, string roleArn, string sessionName, AssumeRoleRequest kw)
        {
            return await Poll(
                () => TryAssume(client, roleArn, sessionName, kw),
                r => r is AssumeRoleResponse,
                timeoutS: 240.0,
                intervalS: 3.0,
                description: $"role {roleArn} became assumable");
        }

        var scenario = "iam-sts-role-policy-requestedregion";
        var account = ctx.Account;
        var payload = "role-policy-region-scoped"u8.ToArray();
        var homeKey = "role-policy-region/home-write.bin";
        var awayKey = "role-policy-region/away-denied-write.bin";
        var controlKey = "role-policy-region/away-control-write.bin";

        var awayS3Owner = ctx.S3Client(region: otherRegion);
        var homeBucket = await NewBucket(scenario, s3, ctx.Region);
        var awayBucket = await NewBucket(scenario, awayS3Owner, otherRegion);

        // GetBucketLocation answers an empty LocationConstraint for us-east-1.
        static async Task<string> Located(AmazonS3Client client, string bucket)
        {
            var location = (await client.GetBucketLocationAsync(new GetBucketLocationRequest { BucketName = bucket })).Location?.Value;
            return string.IsNullOrEmpty(location) ? "us-east-1" : location;
        }

        var homeRegionReported = await Located(s3, homeBucket);
        var awayRegionReported = await Located(awayS3Owner, awayBucket);
        Ensure(
            homeRegionReported == ctx.Region,
            $"the home bucket is not in {Py.Repr(ctx.Region)}: GetBucketLocation reports {Py.Repr(homeRegionReported)}");
        Ensure(
            awayRegionReported == otherRegion,
            $"the away bucket is not in {Py.Repr(otherRegion)}: GetBucketLocation reports {Py.Repr(awayRegionReported)}");

        List<string> arns = [$"arn:aws:s3:::{homeBucket}/*", $"arn:aws:s3:::{awayBucket}/*"];

        var roleName = FidelityContext.UniqueName("sim2real-xsvc-reqreg-role-");
        JsonNode? roleTrust = new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject
            {
                ["Effect"] = "Allow",
                ["Principal"] = new JsonObject { ["AWS"] = $"arn:aws:iam::{account}:root" },
                ["Action"] = new JsonArray((JsonNode?)"sts:AssumeRole"),
            }),
        };
        var roleArn = (await iam.CreateRoleAsync(new CreateRoleRequest
        {
            RoleName = roleName,
            AssumeRolePolicyDocument = Dumps(roleTrust),
            MaxSessionDuration = 3600,
            Tags = TagsKv(scenario),
        })).Role.Arn;
        ctx.OnCleanup(() => DropRole(roleName));

        // --- The policy under test lives on the ROLE ITSELF -- no session policy is ever passed to
        // AssumeRole in this check. s3:PutObject is granted on both buckets ONLY when the request's
        // own region equals the runner's region.
        var regionScopedPolicy = Allow(
            new JsonArray("s3:PutObject", "s3:GetObject"),
            ToJson(arns),
            condition: new JsonObject { ["StringEquals"] = new JsonObject { ["aws:RequestedRegion"] = ctx.Region } });
        await iam.PutRolePolicyAsync(new PutRolePolicyRequest
        {
            RoleName = roleName,
            PolicyName = "sim2real-xsvc-region-scoped",
            PolicyDocument = Dumps(regionScopedPolicy),
        });

        var sessionName = FidelityContext.UniqueName("sim2real-xsvc-sess-");
        var session = await WaitAssumable(sts, roleArn, sessionName, new AssumeRoleRequest());
        await WaitCredsActive(((AssumeRoleResponse)session!).Credentials);
        var home = ctx.S3Client(credentials: ((AssumeRoleResponse)session!).Credentials);
        var away = ctx.S3Client(region: otherRegion, credentials: ((AssumeRoleResponse)session!).Credentials);

        // --- Both legs are the SAME session, asserted first: the divergence below is a statement
        // about the request's region, not about which of two sessions made it.
        var homeIdent = await ctx.StsClient(
            credentials: ((AssumeRoleResponse)session!).Credentials).GetCallerIdentityAsync(new GetCallerIdentityRequest());
        var awayIdent = await ctx.StsClient(
            region: otherRegion,
            credentials: ((AssumeRoleResponse)session!).Credentials).GetCallerIdentityAsync(new GetCallerIdentityRequest());
        Ensure(
            homeIdent.UserId == awayIdent.UserId,
            $"both attempts must be made by the SAME session or the comparison is meaningless; the two region-pinned clients report {Py.Repr(homeIdent.UserId)} and {Py.Repr(awayIdent.UserId)}");

        // --- POSITIVE half: the permitted region round-trips real bytes.
        await PollAllowed(
            () => home.PutObjectAsync(new PutObjectRequest { BucketName = homeBucket, Key = homeKey, InputStream = new MemoryStream(payload) }),
            what: $"s3:PutObject inside the permitted region {ctx.Region}");
        var homeBody = await S3Fidelity.GetBytes(home, homeBucket, homeKey);
        Ensure(Py.Equal(homeBody, payload), $"the permitted-region round-trip failed: read back {Py.Repr(homeBody)} instead of {Py.Repr(payload)}");

        // --- The same credentials, one region away: no session policy exists here, so this denial can
        // only come from the role's OWN permissions policy.
        var awayCode = await PollDenied(
            () => away.PutObjectAsync(new PutObjectRequest { BucketName = awayBucket, Key = awayKey, InputStream = new MemoryStream(payload) }),
            "AccessDenied",
            what: $"s3:PutObject in {otherRegion}, outside the role policy's aws:RequestedRegion");
        Ensure(
            awayCode == "AccessDenied",
            $"a request whose region is not {Py.Repr(ctx.Region)} must be refused by the role's own aws:RequestedRegion condition; got {Py.Repr(awayCode)} against a bucket in {otherRegion}");
        var awayError = await Error(() => away.PutObjectAsync(new PutObjectRequest
        {
            BucketName = awayBucket,
            Key = awayKey,
            InputStream = new MemoryStream(payload),
        }));
        var expectedMessage = $"User: arn:aws:sts::{account}:assumed-role/{roleName}/{sessionName} is not authorized to perform: s3:PutObject on resource: \"arn:aws:s3:::{awayBucket}/{awayKey}\" because no identity-based policy allows the s3:PutObject action";
        Ensure(
            awayError == ("AccessDenied", expectedMessage),
            $"the region-conditioned denial must carry S3's exact AccessDenied message {Py.Repr(expectedMessage)}; got {Py.Repr(awayError)}");

        // --- EFFECT ABSENT, observed with the bucket owner's identity in the away region.
        var awayHeadCode = await Outcome(() => awayS3Owner.GetObjectMetadataAsync(new GetObjectMetadataRequest
        {
            BucketName = awayBucket,
            Key = awayKey,
        }));
        Ensure(
            awayHeadCode == "404",
            $"the denied cross-region PutObject left an object behind at {Py.Repr(awayKey)}: HeadObject by the bucket owner in {otherRegion} returned {Py.Repr(awayHeadCode)} instead of 404");

        // --- POSITIVE CONTROL: the same role, same trust policy, with its permissions policy swapped
        // for an UNCONDITIONAL one, must reach the second region too -- proving the first denial came
        // from the condition and not from the away bucket, the away region, or the role itself.
        await iam.DeleteRolePolicyAsync(new DeleteRolePolicyRequest { RoleName = roleName, PolicyName = "sim2real-xsvc-region-scoped" });
        await iam.PutRolePolicyAsync(new PutRolePolicyRequest
        {
            RoleName = roleName,
            PolicyName = "sim2real-xsvc-region-scoped",
            PolicyDocument = Dumps(Allow(new JsonArray("s3:PutObject", "s3:GetObject"), ToJson(arns))),
        });
        var controlSession = await WaitAssumable(sts, roleArn, FidelityContext.UniqueName("sim2real-xsvc-sess-"), new AssumeRoleRequest());
        await WaitCredsActive(((AssumeRoleResponse)controlSession!).Credentials);
        var controlAway = ctx.S3Client(region: otherRegion, credentials: ((AssumeRoleResponse)controlSession!).Credentials);
        await PollAllowed(
            () => controlAway.PutObjectAsync(new PutObjectRequest
            {
                BucketName = awayBucket,
                Key = controlKey,
                InputStream = new MemoryStream(payload),
            }),
            what: $"control session s3:PutObject in {otherRegion} with no region condition");
        var controlBody = await S3Fidelity.GetBytes(controlAway, awayBucket, controlKey);
        Ensure(
            Py.Equal(controlBody, payload),
            $"positive control: with no region condition the bucket in {otherRegion} must be writable and readable by the same role; read back {Py.Repr(controlBody)}");

        // --- The still-conditioned session (minted before the control swap) remains permitted at
        // home, so the away denial was about the request's region, not about the session going stale.
        var stillHome = await S3Fidelity.GetBytes(home, homeBucket, homeKey);
        Ensure(
            Py.Equal(stillHome, payload),
            $"after the away denial the region-scoped session must still work in its permitted region; got {Py.Repr(stillHome)}");
    }

    /// <summary>
    /// The second region, derived from the runner's so the pair never collapses to one. Never us-east-1,
    /// whose S3 CreateBucket takes no LocationConstraint and would hide a constraint bug.
    /// </summary>
    private static string OtherRegion(string region)
    {
        return region != "us-east-2" ? "us-east-2" : "us-west-2";
    }
}
