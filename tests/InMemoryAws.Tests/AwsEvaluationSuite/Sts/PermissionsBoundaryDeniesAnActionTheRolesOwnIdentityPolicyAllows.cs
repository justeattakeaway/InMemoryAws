// Translated from behavioral/sts/check_permissions_boundary_denies_an_action_the_roles_own_identity_policy_allows.py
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

/// <summary>sts.permissions-boundary-denies-an-action-the-roles-own-identity-policy-allows</summary>
[Category("AwsEvaluationSuite")]
public sealed class PermissionsBoundaryDeniesAnActionTheRolesOwnIdentityPolicyAllows
{
    // What _outcome returns for a call that succeeded: an object no error code can equal.
    private const string Succeeded = "<succeeded>";

    /// <summary>
    /// A role whose inline policy allows s3:* but whose permissions boundary allows only s3:ListBucket can
    /// list but not write, the refused write leaves no object, and detaching only the boundary makes the
    /// identical write succeed.
    /// </summary>
    [Test]
    [DisplayName("sts.permissions-boundary-denies-an-action-the-roles-own-identity-policy-allows")]
    [KnownFidelityGap(FidelityGap.IamEnforcement, "S3 does not apply the caller's IAM policies: a role's permissions boundary never refuses PutObject")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);

        var sts = ctx.Sts;
        var iam = ctx.Iam;
        var s3 = ctx.S3;

        // The error CODE of a failing call, or _SUCCEEDED if it succeeded.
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

        // Bounded poll to a condition. Raises on deadline miss.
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

        // Poll until fn() SUCCEEDS. IAM/STS propagation is per-replica, so a replica can know a new key but not yet its
        // policy; only polling on the expected success is race-free.
        async Task<string> PollAllowed<T>(Func<Task<T>> fn, double timeoutS = 240.0, string what = "call")
        {
            return await Poll(() => Outcome(fn), c => c == Succeeded, timeoutS, intervalS: 3.0, description: $"{what} became permitted");
        }

        // Poll until fn() fails with EXACTLY `expected`; returns the refusal's (code, message). Called only after a
        // positive control on the same session proved the credential live.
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

            if (!string.IsNullOrEmpty(targetRegion) && targetRegion != "us-east-1")
            {
                paramsValue.BucketRegionName = targetRegion;
            }

            await c.PutBucketAsync(paramsValue);
            ctx.OnCleanup(() => DropBucket(bucket, c));
            await c.PutBucketTaggingAsync(new PutBucketTaggingRequest { BucketName = bucket, TagSet = S3Tags(TagsKv(scenario)) });
            return bucket;
        }

        // The AssumeRole response on success, or the error CODE string on failure.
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

        var scenario = "sts-permissions-boundary";
        var bucket = await NewBucket(scenario);
        var payload = "bound"u8.ToArray();
        var controlKey = "boundary-control-write";
        var deniedKey = "boundary-denied-write";

        // The boundary: a customer-managed policy allowing ONE s3 action on this bucket only.
        var boundaryDoc = Allow(new JsonArray((JsonNode?)"s3:ListBucket"), $"arn:aws:s3:::{bucket}");
        var boundary = (await iam.CreatePolicyAsync(new CreatePolicyRequest
        {
            PolicyName = FidelityContext.UniqueName("sim2real-behav-sts-pol-"),
            PolicyDocument = Dumps(boundaryDoc),
            Tags = TagsKv(scenario),
        })).Policy;
        var boundaryArn = boundary.Arn;
        ctx.OnCleanup(() => iam.DeletePolicyAsync(new DeletePolicyRequest { PolicyArn = boundaryArn }));

        // The role: identity policy allows s3:* on the bucket and its objects -- strictly WIDER than
        // the boundary, which is the whole point.
        var roleName = FidelityContext.UniqueName("sim2real-behav-sts-role-");
        var role = (await iam.CreateRoleAsync(new CreateRoleRequest
        {
            RoleName = roleName,
            AssumeRolePolicyDocument = Dumps(TrustRoot()),
            MaxSessionDuration = 3600,
            PermissionsBoundary = boundaryArn,
            Tags = TagsKv(scenario),
        })).Role;
        ctx.OnCleanup(() => DropRole(roleName));
        var roleArn = role.Arn;
        await iam.PutRolePolicyAsync(new PutRolePolicyRequest
        {
            RoleName = roleName,
            PolicyName = "sim2real-behav-inline",
            PolicyDocument = Dumps(Allow(
                new JsonArray((JsonNode?)"s3:*"),
                new JsonArray($"arn:aws:s3:::{bucket}", $"arn:aws:s3:::{bucket}/*"))),
        });

        var desc = (await iam.GetRoleAsync(new GetRoleRequest { RoleName = roleName })).Role;
        Ensure(
            boundaryArn == desc.PermissionsBoundary.PermissionsBoundaryArn,
            $"the boundary did not attach: GetRole reports {Py.Repr(desc.PermissionsBoundary)}, expected PermissionsBoundaryArn {Py.Repr(boundaryArn)}");

        var session = await WaitAssumable(sts, roleArn, new AssumeRoleRequest());
        await WaitCredsActive(((AssumeRoleResponse)session!).Credentials);
        var scoped = ctx.S3Client(credentials: ((AssumeRoleResponse)session!).Credentials);

        // --- POSITIVE half: the action in the INTERSECTION of identity-allow and boundary-allow.
        // This is also the propagation barrier: until it works, nothing below is a policy decision.
        await PollAllowed(
            () => scoped.ListObjectsV2Async(new ListObjectsV2Request { BucketName = bucket, MaxKeys = 1 }),
            what: "boundary-permitted s3:ListBucket under the scoped session");
        var listed = await scoped.ListObjectsV2Async(new ListObjectsV2Request { BucketName = bucket, MaxKeys = 1 });
        Ensure(
            (int)listed.HttpStatusCode == 200,
            $"the boundary-permitted operation failed, so the intersection cannot be isolated as the cause of anything below: {Py.Repr(listed.ResponseMetadata)}");

        // --- Break exactly ONE thing: an action the identity policy allows and the boundary does not.
        var (putCode, putMessage) = await PollDenied(
            () => scoped.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = deniedKey, InputStream = new MemoryStream(payload) }),
            "AccessDenied",
            what: "s3:PutObject outside the permissions boundary");
        Ensure(
            putCode == "AccessDenied",
            $"a write outside the permissions boundary must be denied even though the role's own identity policy allows s3:* on this bucket; got {Py.Repr(putCode)}. Anything other than AccessDenied -- including a success -- means the boundary was not evaluated");
        var expectedPutMessage = $"User: {((AssumeRoleResponse)session!).AssumedRoleUser.Arn} is not authorized to perform: s3:PutObject on resource: \"arn:aws:s3:::{bucket}/{deniedKey}\" because no permissions boundary allows the s3:PutObject action";
        Ensure(putMessage == expectedPutMessage, $"expected the refusal message {Py.Repr(expectedPutMessage)}, got {Py.Repr(putMessage)}");

        // --- EFFECT ABSENT: the refused write left nothing behind, checked with the bucket owner's
        // identity so the observation does not depend on the scoped session's permissions.
        var headCode = await ErrorCode(() => s3.GetObjectMetadataAsync(new GetObjectMetadataRequest { BucketName = bucket, Key = deniedKey }));
        Ensure(
            headCode == "404",
            $"the denied PutObject left an object behind at {Py.Repr(deniedKey)}: HeadObject by the bucket owner returned {Py.Repr(headCode)} instead of 404");

        // --- POSITIVE CONTROL: detach the boundary, change nothing else, and the IDENTICAL write must
        // succeed and round-trip its bytes. A fresh session is used because a boundary change does
        // not deterministically apply to an already-issued session.
        await iam.DeleteRolePermissionsBoundaryAsync(new DeleteRolePermissionsBoundaryRequest { RoleName = roleName });
        var controlSession = await WaitAssumable(sts, roleArn, new AssumeRoleRequest());
        await WaitCredsActive(((AssumeRoleResponse)controlSession!).Credentials);
        var unbounded = ctx.S3Client(credentials: ((AssumeRoleResponse)controlSession!).Credentials);
        await PollAllowed(
            () => unbounded.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = controlKey, InputStream = new MemoryStream(payload) }),
            what: "s3:PutObject with the permissions boundary detached");
        var controlBody = await S3Fidelity.GetBytes(unbounded, bucket, controlKey);
        Ensure(
            Py.Equal(controlBody, payload),
            $"positive control: with the boundary detached the identical write must succeed and round -trip; got {Py.Repr(controlBody)} instead of {Py.Repr(payload)}");

        // --- The boundary was the ONLY thing that changed: GetRole must now report no boundary, and the
        // role's own inline policy must be byte-identical to what it was when the write was refused.
        var after = (await iam.GetRoleAsync(new GetRoleRequest { RoleName = roleName })).Role;
        Ensure(
            after.PermissionsBoundary is null,
            $"the control leg must have detached the boundary and nothing else; GetRole still reports {Py.Repr(after.PermissionsBoundary)}");
        JsonNode? stillInline = Document((await iam.GetRolePolicyAsync(new GetRolePolicyRequest
        {
            RoleName = roleName,
            PolicyName = "sim2real-behav-inline",
        })).PolicyDocument);
        Ensure(
            Py.Equal(stillInline, Allow(new JsonArray((JsonNode?)"s3:*"), new JsonArray($"arn:aws:s3:::{bucket}", $"arn:aws:s3:::{bucket}/*"))),
            $"the role's own identity policy must be unchanged across both legs, or the denial and the success differ by more than the boundary; IAM reports {Py.Repr(stillInline)}");

        // --- and the earlier refusal is still the only reason that key is absent: the control wrote to
        // its own key, so the denied key must STILL not exist.
        var headAgain = await ErrorCode(() => s3.GetObjectMetadataAsync(new GetObjectMetadataRequest { BucketName = bucket, Key = deniedKey }));
        Ensure(
            headAgain == "404",
            $"the key the boundary-denied PutObject named must still be absent after the control wrote to a different key; HeadObject returned {Py.Repr(headAgain)} instead of 404");
    }
}
