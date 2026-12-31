// Translated from behavioral/sts/check_managed_policy_arn_and_inline_session_policy_intersect_to_the_narrower_of_the_two.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
#pragma warning disable CS0618 // The check reads PackedPolicySize, which the SDK marks obsolete.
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

/// <summary>sts.managed-policy-arn-and-inline-session-policy-intersect-to-the-narrower-of-the-two</summary>
[Category("AwsEvaluationSuite")]
public sealed class ManagedPolicyArnAndInlineSessionPolicyIntersectToTheNarrowerOfTheTwo
{
    // What _outcome returns for a call that succeeded: an object no error code can equal.
    private const string Succeeded = "<succeeded>";

    /// <summary>
    /// PolicyArns and Policy on one AssumeRole union their Allows, and that set intersects the role policy:
    /// an action allowed by only one session document passes; one the role or the set lacks is
    /// AccessDenied. Controls: no session policy, then a widened role, each make the denied call pass.
    /// Reference: https://docs.aws.amazon.com/IAM/latest/UserGuide/access_policies.html#policies_session
    /// </summary>
    [Test]
    [DisplayName("sts.managed-policy-arn-and-inline-session-policy-intersect-to-the-narrower-of-the-two")]
    [KnownFidelityGap(FidelityGap.IamEnforcement, "S3 does not apply the caller's IAM policies: a session calls operations its role's policy does not grant")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);

        var sts = ctx.Sts;
        var iam = ctx.Iam;
        var s3 = ctx.S3;

        // The error CODE of a failing call, or _SUCCEEDED -- an object no code can equal -- if it succeeded. Polls wait
        // on it in both directions.
        async Task<string> Outcome(Func<Task> fn)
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

        // The error CODE of a call that must be refused; raises when it SUCCEEDS.
        async Task<string> ErrorCode<T>(Func<Task<T>> fn)
        {
            var got = await Outcome(fn);

            if (got == Succeeded)
            {
                throw Fail("expected the call to be refused, but it SUCCEEDED");
            }

            return got;
        }

        // Bounded poll to a condition. Raises on deadline miss -- never a bare sleep.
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

        // Poll until fn() SUCCEEDS. IAM/STS propagation is per-replica, so a replica that already holds a new key can
        // still lack its policy; only the expected success is a safe barrier.
        async Task<string> PollAllowed<T>(Func<Task<T>> fn, double timeoutS = 240.0, string what = "call")
        {
            return await Poll(() => Outcome(fn), c => c == Succeeded, timeoutS, intervalS: 3.0, description: $"{what} became permitted");
        }

        // Poll until fn() fails with EXACTLY `expected`; return the refusal's (code, message). Called only after a
        // positive control proved the session live.
        async Task<(string, string)> PollDenied(Func<Task> fn, string expected, double timeoutS = 180.0, string what = "call")
        {
            async Task<(string, string)> Probe()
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

            return await Poll(
                Probe,
                r => r.Item1 != Succeeded && r.Item1 == expected,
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
                () => Outcome(() => iam.GetRoleAsync(new GetRoleRequest { RoleName = roleName })),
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
                () => Outcome(() => c.HeadBucketAsync(new HeadBucketRequest { BucketName = bucket })),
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
            // us-east-1 is a genuine S3 CreateBucket quirk: it rejects an explicit LocationConstraint.
            if (!string.IsNullOrEmpty(targetRegion) && targetRegion != "us-east-1")
            {
                paramsValue.BucketRegionName = targetRegion;
            }

            await c.PutBucketAsync(paramsValue);
            ctx.OnCleanup(() => DropBucket(bucket, c));
            await c.PutBucketTaggingAsync(new PutBucketTaggingRequest { BucketName = bucket, TagSet = S3Tags(TagsKv(scenario)) });
            return bucket;
        }

        // The AssumeRole response on success, or the error CODE string on failure -- so `result == "AccessDenied"`
        // proves the code AND that no credentials were issued.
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
            // Trust-policy propagation is real: the first AssumeRole against a new role fails for
            // seconds. Establishing this positive control BEFORE any negative assertion is what keeps
            // a still-propagating grant from being read as a refusal.
            return await Poll(
                () => TryAssume(client, roleArn, kw),
                r => r is AssumeRoleResponse,
                timeoutS: 240.0,
                intervalS: 3.0,
                description: $"role {roleArn} became assumable");
        }

        var scenario = "sts-session-policy-set-algebra";
        var bucket = await NewBucket(scenario);
        var payload = "intersect"u8.ToArray();
        var readKey = "session-set-readable";
        var deniedPutKey = "session-set-denied-write";
        var controlPutKey = "session-set-control-write";
        await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = readKey, InputStream = new MemoryStream(payload) });

        var bucketArn = $"arn:aws:s3:::{bucket}";
        var objectsArn = $"arn:aws:s3:::{bucket}/*";

        // ROLE identity policy: ListBucket, GetObject, PutObject. Deliberately does NOT include
        // GetBucketTagging, which is the action both session documents will allow.
        JsonNode? roleDoc = new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(
                new JsonObject { ["Effect"] = "Allow", ["Action"] = new JsonArray((JsonNode?)"s3:ListBucket"), ["Resource"] = bucketArn },
                new JsonObject { ["Effect"] = "Allow", ["Action"] = new JsonArray("s3:GetObject", "s3:PutObject"), ["Resource"] = objectsArn }),
        };

        // SESSION DOCUMENT A, supplied by ARN: ListBucket, GetObject, GetBucketTagging.
        var managed = (await iam.CreatePolicyAsync(new CreatePolicyRequest
        {
            PolicyName = FidelityContext.UniqueName("sim2real-behav-sts-pol-"),
            PolicyDocument = Dumps(new JsonObject
            {
                ["Version"] = "2012-10-17",
                ["Statement"] = new JsonArray(
                    new JsonObject
                    {
                        ["Effect"] = "Allow",
                        ["Action"] = new JsonArray("s3:ListBucket", "s3:GetBucketTagging"),
                        ["Resource"] = bucketArn,
                    },
                    new JsonObject { ["Effect"] = "Allow", ["Action"] = new JsonArray((JsonNode?)"s3:GetObject"), ["Resource"] = objectsArn }),
            }),
            Tags = TagsKv(scenario),
        })).Policy;
        var managedArn = managed.Arn;
        ctx.OnCleanup(() => iam.DeletePolicyAsync(new DeletePolicyRequest { PolicyArn = managedArn }));

        // SESSION DOCUMENT B, supplied inline on the same call: GetObject, GetBucketTagging.
        // It deliberately OMITS ListBucket (which A has) and PutObject (which the role has).
        JsonNode? inlineSessionPolicy = new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(
                new JsonObject { ["Effect"] = "Allow", ["Action"] = new JsonArray((JsonNode?)"s3:GetBucketTagging"), ["Resource"] = bucketArn },
                new JsonObject { ["Effect"] = "Allow", ["Action"] = new JsonArray((JsonNode?)"s3:GetObject"), ["Resource"] = objectsArn }),
        };

        var roleName = FidelityContext.UniqueName("sim2real-behav-sts-role-");
        var roleArn = (await iam.CreateRoleAsync(new CreateRoleRequest
        {
            RoleName = roleName,
            AssumeRolePolicyDocument = Dumps(TrustRoot()),
            MaxSessionDuration = 3600,
            Tags = TagsKv(scenario),
        })).Role.Arn;
        ctx.OnCleanup(() => DropRole(roleName));
        await iam.PutRolePolicyAsync(new PutRolePolicyRequest
        {
            RoleName = roleName,
            PolicyName = "sim2real-behav-inline",
            PolicyDocument = Dumps(roleDoc),
        });

        var scopedSession = await WaitAssumable(
            sts,
            roleArn,
            new AssumeRoleRequest { PolicyArns = [new PolicyDescriptorType { Arn = managedArn }], Policy = Dumps(inlineSessionPolicy) });
        await WaitCredsActive(((AssumeRoleResponse)scopedSession!).Credentials);
        var scoped = ctx.S3Client(credentials: ((AssumeRoleResponse)scopedSession!).Credentials);

        var packed = ((AssumeRoleResponse)scopedSession!).PackedPolicySize;
        Ensure(
            packed is not null && 1 <= packed && packed <= 100,
            $"AssumeRole must report PackedPolicySize as a 1..100 percentage whenever session policies are supplied; got {Py.Repr(packed)} -- a missing value means nothing was packed");

        // --- Leg 1: the action EVERYTHING allows. This is the propagation barrier as well as the
        // data-plane round trip: until it works, no refusal below is a policy decision.
        await PollAllowed(
            () => scoped.GetObjectAsync(new GetObjectRequest { BucketName = bucket, Key = readKey }),
            what: "s3:GetObject, allowed by the role and by both session documents");
        var body = await S3Fidelity.GetBytes(scoped, bucket, readKey);
        Ensure(
            Py.Equal(body, payload),
            $"the operation allowed by the role and by BOTH session documents must succeed and round-trip its bytes; got {Py.Repr(body)} instead of {Py.Repr(payload)}");

        // --- Leg 2: allowed by session document A only. If the two documents were intersected with each
        // other this would be denied; AWS unions them, so it must succeed.
        await PollAllowed(
            () => scoped.ListObjectsV2Async(new ListObjectsV2Request { BucketName = bucket, MaxKeys = 1 }),
            what: "s3:ListBucket, allowed by the PolicyArns document only");
        var listing = await scoped.ListObjectsV2Async(new ListObjectsV2Request { BucketName = bucket });
        Ensure(
            ((listing.S3Objects ?? []).Select(o => o.Key).ToHashSet()).SetEquals([readKey]),
            $"s3:ListBucket is allowed by the PolicyArns session document and by the role but NOT by the inline Policy document, and multiple session policies UNION their Allows, so the listing must succeed and show exactly the seeded object; got {Py.Repr(((listing.S3Objects ?? []).Select(o => o.Key)).Order(StringComparer.Ordinal).ToList())}");

        // --- Leg 3: allowed by BOTH session documents, NOT by the role. Break exactly one thing --
        // the role's side of the intersection.
        var (taggingCode, taggingMessage) = await PollDenied(
            () => scoped.GetBucketTaggingAsync(new GetBucketTaggingRequest { BucketName = bucket }),
            "AccessDenied",
            what: "s3:GetBucketTagging, allowed by both session documents but not by the role");
        Ensure(
            taggingCode == "AccessDenied",
            $"s3:GetBucketTagging is allowed by BOTH session documents but not by the role's identity policy, so the intersection with the role must refuse it; got {Py.Repr(taggingCode)}");
        var expectedTaggingMessage = $"User: {((AssumeRoleResponse)scopedSession!).AssumedRoleUser.Arn} is not authorized to perform: s3:GetBucketTagging on resource: \"{bucketArn}\" because no identity-based policy allows the s3:GetBucketTagging action";
        Ensure(
            taggingMessage == expectedTaggingMessage,
            $"expected the refusal message {Py.Repr(expectedTaggingMessage)}, got {Py.Repr(taggingMessage)}");

        // --- Leg 4: allowed by the ROLE, by NEITHER session document. The session set caps at all.
        var (putCode, putMessage) = await PollDenied(
            () => scoped.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = deniedPutKey, InputStream = new MemoryStream(payload) }),
            "AccessDenied",
            what: "s3:PutObject, allowed by the role but by neither session document");
        Ensure(
            putCode == "AccessDenied",
            $"s3:PutObject is allowed by the role's identity policy but by neither session document, so the session policy set must refuse it; got {Py.Repr(putCode)}");
        var expectedPutMessage = $"User: {((AssumeRoleResponse)scopedSession!).AssumedRoleUser.Arn} is not authorized to perform: s3:PutObject on resource: \"arn:aws:s3:::{bucket}/{deniedPutKey}\" because no session policy allows the s3:PutObject action";
        Ensure(putMessage == expectedPutMessage, $"expected the refusal message {Py.Repr(expectedPutMessage)}, got {Py.Repr(putMessage)}");

        // --- EFFECT ABSENT, observed with the bucket owner's identity.
        var headCode = await ErrorCode(() => s3.GetObjectMetadataAsync(new GetObjectMetadataRequest { BucketName = bucket, Key = deniedPutKey }));
        Ensure(
            headCode == "404",
            $"the denied PutObject left an object behind at {Py.Repr(deniedPutKey)}: HeadObject by the bucket owner returned {Py.Repr(headCode)} instead of 404");

        // --- CONTROL 1 for leg 4: the same role, NO session policy. The write must succeed and
        // round-trip, which isolates the session policy set as the cause of leg 4 rather than a defect
        // in the role's own policy.
        var controlSession = await WaitAssumable(sts, roleArn, new AssumeRoleRequest());
        await WaitCredsActive(((AssumeRoleResponse)controlSession!).Credentials);
        var control = ctx.S3Client(credentials: ((AssumeRoleResponse)controlSession!).Credentials);
        var controlPacked = ((AssumeRoleResponse)controlSession!).PackedPolicySize;
        Ensure(
            controlPacked is not null && 1 <= controlPacked && controlPacked <= 100,
            $"AssumeRole reports PackedPolicySize as a 1..100 percentage even with NO session policy supplied (measured on real AWS, us-west-2); got {Py.Repr(controlPacked)}");
        Ensure(
            packed > controlPacked,
            $"the session carrying two extra policy documents must pack to a strictly larger fraction of the limit than the session carrying none; got {Py.Repr(packed)} vs {Py.Repr(controlPacked)}, which would mean the supplied session policies were not packed into the session at all");
        await PollAllowed(
            () => control.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = controlPutKey, InputStream = new MemoryStream(payload) }),
            what: "control session s3:PutObject with no session policy");
        var controlGet = await S3Fidelity.GetBytes(control, bucket, controlPutKey);
        Ensure(
            Py.Equal(controlGet, payload),
            $"positive control: with NO session policy the write the role allows must succeed and round-trip; the control read back {Py.Repr(controlGet)} instead of {Py.Repr(payload)}");

        // --- CONTROL 2 for leg 3: widen the ROLE to include GetBucketTagging, change nothing else, and
        // re-assume with the SAME two session documents. It must now succeed, which is what makes the
        // role -- and not some property of GetBucketTagging or of the PolicyArns mechanism -- the cause
        // of leg 3's denial.
        var widened = JsonNode.Parse(Dumps(roleDoc));
        widened!["Statement"]!.AsArray().Add((JsonNode?)new JsonObject { ["Effect"] = "Allow", ["Action"] = new JsonArray((JsonNode?)"s3:GetBucketTagging"), ["Resource"] = bucketArn });
        await iam.PutRolePolicyAsync(new PutRolePolicyRequest
        {
            RoleName = roleName,
            PolicyName = "sim2real-behav-inline",
            PolicyDocument = Dumps(widened),
        });
        var widenedSession = await WaitAssumable(
            sts,
            roleArn,
            new AssumeRoleRequest { PolicyArns = [new PolicyDescriptorType { Arn = managedArn }], Policy = Dumps(inlineSessionPolicy) });
        await WaitCredsActive(((AssumeRoleResponse)widenedSession!).Credentials);
        var widenedScoped = ctx.S3Client(credentials: ((AssumeRoleResponse)widenedSession!).Credentials);
        await PollAllowed(
            () => widenedScoped.GetBucketTaggingAsync(new GetBucketTaggingRequest { BucketName = bucket }),
            what: "s3:GetBucketTagging once the ROLE also allows it");
        var tagSet = ((await widenedScoped.GetBucketTaggingAsync(new GetBucketTaggingRequest { BucketName = bucket })).TagSet ?? []).ToDictionary(t => t.Key, t => t.Value);
        Ensure(
            tagSet.GetValueOrDefault("sim2real") == scenario,
            $"positive control: with the role widened, the action both session documents already allowed must succeed and return the bucket's real tags; got {Py.Repr(tagSet)}");
    }
}
