// Translated from behavioral/sts/check_deleting_the_role_invalidates_credentials_already_issued_and_recreating_it_by_name_does_not_restore_them.py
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

/// <summary>sts.deleting-the-role-invalidates-credentials-already-issued-and-recreating-it-by-name-does-not-restore-them</summary>
[Category("AwsEvaluationSuite")]
public sealed class DeletingTheRoleInvalidatesCredentialsAlreadyIssuedAndRecreatingItByNameDoesNotRestoreThem
{
    private const string Succeeded = "<call succeeded>";
    private const string UnknownKeyMessage = "The AWS Access Key Id you provided does not exist in our records.";

    /// <summary>
    /// Deleting a role makes sessions already issued from it fail with InvalidAccessKeyId, and recreating
    /// the role by name with identical policies does not restore them (new RoleId), while a session assumed
    /// from the recreated role reads the object normally.
    /// </summary>
    [Test]
    [DisplayName("sts.deleting-the-role-invalidates-credentials-already-issued-and-recreating-it-by-name-does-not-restore-them")]
    [KnownFidelityGap(FidelityGap.IamEnforcement, "S3 does not apply the caller's IAM policies: nor does it refuse the sessions of a deleted role")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);

        var sts = ctx.Sts;
        var iam = ctx.Iam;
        var s3 = ctx.S3;

        // The error CODE of a failing call, or the _SUCCEEDED sentinel if it succeeded. The sentinel is not code-shaped,
        // so an unexpected success never equals an expected code.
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

        // The (code, message) of a failing call; raises AssertionError when it succeeds.
        static Task<(string Code, string Message)> Refusal(Func<Task> fn) =>
            IamFidelity.Error(fn, "expected a refusal, but the call succeeded");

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

        // Poll until fn() SUCCEEDS: IAM/STS propagation is per-replica, so a replica holding a new key can still lack
        // its policy and a single-shot success assertion is racy.
        async Task<string> PollAllowed<T>(Func<Task<T>> fn, double timeoutS = 240.0, string what = "call")
        {
            return await Poll(() => ErrorCode(fn), c => c == Succeeded, timeoutS, intervalS: 3.0, description: $"{what} became permitted");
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

        var account = ctx.Account;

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

        JsonNode? Allow(JsonNode? actions, string resource = "*")
        {
            return new JsonObject
            {
                ["Version"] = "2012-10-17",
                ["Statement"] = new JsonArray(new JsonObject { ["Effect"] = "Allow", ["Action"] = actions?.DeepClone(), ["Resource"] = resource }),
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

        // As _drop_role, but a no-op if the role is already gone.
        async Task DropRoleIfPresent(string roleName)
        {
            if (await ErrorCode(() => iam.GetRoleAsync(new GetRoleRequest { RoleName = roleName })) == "NoSuchEntity")
            {
                return;
            }

            await DropRole(roleName);
        }

        // create_role, returning the Role dict or the error CODE: IAM is eventually consistent about a just-deleted role
        // name becoming free again.
        async Task<object?> TryCreateRole(string roleName, JsonNode? trustPolicy, string scenario)
        {
            try
            {
                return (await iam.CreateRoleAsync(new CreateRoleRequest
                {
                    RoleName = roleName,
                    AssumeRolePolicyDocument = Dumps(trustPolicy),
                    MaxSessionDuration = 3600,
                    Tags = TagsKv(scenario),
                })).Role;
            }
            catch (AmazonServiceException exc)
            {
                return exc.ErrorCode;
            }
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
            // Tagged so tag-based cleanup can find it.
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

        var scenario = "sts-deleted-role-invalidates-sessions";
        var bucket = await NewBucket(scenario);
        var payload = "role-identity"u8.ToArray();
        var key = "deleted-role-object";
        await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = key, InputStream = new MemoryStream(payload) });
        var objectsArn = $"arn:aws:s3:::{bucket}/*";

        var trust = TrustRoot();
        var inline = Allow(new JsonArray((JsonNode?)"s3:GetObject"), objectsArn);

        var roleName = FidelityContext.UniqueName("sim2real-behav-sts-role-");
        var created = (await iam.CreateRoleAsync(new CreateRoleRequest
        {
            RoleName = roleName,
            AssumeRolePolicyDocument = Dumps(trust),
            MaxSessionDuration = 3600,
            Tags = TagsKv(scenario),
        })).Role;
        // Registered immediately, and tolerant of the role already being gone -- this check deletes it
        // itself halfway through and then recreates it under the same name.
        ctx.OnCleanup(() => DropRoleIfPresent(roleName));
        var oldRoleId = created.RoleId;
        var roleArn = created.Arn;
        await iam.PutRolePolicyAsync(new PutRolePolicyRequest
        {
            RoleName = roleName,
            PolicyName = "sim2real-behav-inline",
            PolicyDocument = Dumps(inline),
        });

        // --- Session OLD, and the propagation barrier: it must demonstrably read the object first.
        var old = await WaitAssumable(sts, roleArn, new AssumeRoleRequest());
        await WaitCredsActive(((AssumeRoleResponse)old!).Credentials);
        var oldS3 = ctx.S3Client(credentials: ((AssumeRoleResponse)old!).Credentials);
        await PollAllowed(
            () => oldS3.GetObjectAsync(new GetObjectRequest { BucketName = bucket, Key = key }),
            what: "session OLD reading the object the role grants");
        var oldReadBefore = await S3Fidelity.GetBytes(oldS3, bucket, key);
        Ensure(
            Py.Equal(oldReadBefore, payload),
            $"the session could not read the object before the role was deleted, so there is nothing to invalidate; got {Py.Repr(oldReadBefore)}");

        // --- Break exactly one thing: delete the role. Nothing about the object, the bucket or the
        // credentials changes.
        await DropRole(roleName);
        var codeAfterDelete = await Poll(
            () => ErrorCode(() => oldS3.GetObjectAsync(new GetObjectRequest { BucketName = bucket, Key = key })),
            c => c != Succeeded,
            timeoutS: 240.0,
            intervalS: 3.0,
            description: "session OLD stopped working after its role was deleted");
        Ensure(
            codeAfterDelete == "InvalidAccessKeyId",
            $"a session issued from a role that has since been deleted must be rejected with InvalidAccessKeyId -- at credential resolution, before any policy is consulted; got {Py.Repr(codeAfterDelete)}");
        var refusalAfterDelete = await Refusal(() => oldS3.GetObjectAsync(new GetObjectRequest { BucketName = bucket, Key = key }));
        Ensure(refusalAfterDelete == ("InvalidAccessKeyId", UnknownKeyMessage), Py.Repr(refusalAfterDelete));

        // --- Recreate the role by NAME with byte-identical policies. The only thing that cannot be
        // recreated is the RoleId, and that is the whole mechanism.
        var recreated = await Poll(
            () => TryCreateRole(roleName, trust?.DeepClone(), scenario),
            r => r is Role,
            timeoutS: 180.0,
            intervalS: 3.0,
            description: $"role {roleName} could be recreated under the same name");
        var newRoleId = ((Role)recreated!).RoleId;
        var newRoleArn = ((Role)recreated!).Arn;
        await iam.PutRolePolicyAsync(new PutRolePolicyRequest
        {
            RoleName = roleName,
            PolicyName = "sim2real-behav-inline",
            PolicyDocument = Dumps(inline),
        });
        Ensure(
            oldRoleId != newRoleId,
            $"the recreated role reused the RoleId {Py.Repr(newRoleId)}, which would invalidate the premise of this check -- the claim is that a role's identity is its id and not its name");
        Ensure(
            newRoleArn == roleArn,
            $"the recreated role must carry the IDENTICAL ARN, so the only difference between the two roles is the RoleId; got {Py.Repr(newRoleArn)} != {Py.Repr(roleArn)}");
        Ensure(
            Py.Equal(
                Document((await iam.GetRolePolicyAsync(new GetRolePolicyRequest { RoleName = roleName, PolicyName = "sim2real-behav-inline" })).PolicyDocument),
                inline),
            "the recreated role's inline policy must be byte-identical to the deleted role's, or the old session's continued failure could be explained by a different grant");

        // --- The load-bearing assertion, and the one that does not depend on which code AWS chose: the
        // OLD session's outcome is UNCHANGED by the recreation.
        var codeAfterRecreate = await Poll(
            () => ErrorCode(() => oldS3.GetObjectAsync(new GetObjectRequest { BucketName = bucket, Key = key })),
            c => c == codeAfterDelete,
            timeoutS: 180.0,
            intervalS: 3.0,
            description: "session OLD kept failing with the same code after the role was recreated");
        Ensure(
            codeAfterRecreate == codeAfterDelete,
            $"recreating the role by name must NOT change the outcome for the OLD session: {Py.Repr(codeAfterDelete)} became {Py.Repr(codeAfterRecreate)}. A success here would mean sessions are bound to a role NAME, so deleting a leaked role would not actually revoke anything");
        var refusalAfterRecreate = await Refusal(() => oldS3.GetObjectAsync(new GetObjectRequest { BucketName = bucket, Key = key }));
        Ensure(refusalAfterRecreate == ("InvalidAccessKeyId", UnknownKeyMessage), Py.Repr(refusalAfterRecreate));

        // --- POSITIVE CONTROL: a session from the recreated role reads the same object. This separates
        // "the old credentials are dead" from "the bucket, the object or the policy broke".
        var newValue = await WaitAssumable(sts, roleArn, new AssumeRoleRequest());
        await WaitCredsActive(((AssumeRoleResponse)newValue!).Credentials);
        var newS3 = ctx.S3Client(credentials: ((AssumeRoleResponse)newValue!).Credentials);
        await PollAllowed(
            () => newS3.GetObjectAsync(new GetObjectRequest { BucketName = bucket, Key = key }),
            what: "a session from the RECREATED role reading the same object");
        var newRead = await S3Fidelity.GetBytes(newS3, bucket, key);
        Ensure(
            Py.Equal(newRead, payload),
            $"positive control: a session from the recreated role must read the object normally; got {Py.Repr(newRead)} instead of {Py.Repr(payload)}");

        // --- and the new session really is a different principal: its UserId carries the NEW RoleId.
        var newIdent = await ctx.StsClient(
            credentials: ((AssumeRoleResponse)newValue!).Credentials).GetCallerIdentityAsync(new GetCallerIdentityRequest());
        Ensure(
            newIdent.UserId.Split(":", 1 + 1).ToList()[0] == newRoleId,
            $"the new session's UserId must carry the RECREATED role's id, which is the identifier the old credentials no longer resolve to; got {Py.Repr(newIdent.UserId)} for role id {Py.Repr(newRoleId)}");

        // --- EFFECT SCOPING: the object is intact and readable by its owner throughout.
        var runnerRead = await S3Fidelity.GetBytes(s3, bucket, key);
        Ensure(Py.Equal(runnerRead, payload), $"the object itself became unreadable to its owner, so nothing was proven; got {Py.Repr(runnerRead)}");
    }
}
