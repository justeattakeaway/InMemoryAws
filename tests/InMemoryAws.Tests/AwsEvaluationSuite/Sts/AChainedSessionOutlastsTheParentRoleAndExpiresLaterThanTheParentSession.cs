// Translated from behavioral/sts/check_a_chained_session_outlasts_the_parent_role_and_expires_later_than_the_parent_session.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using Amazon.S3.Model;
using Amazon.SecurityToken;
using Amazon.SecurityToken.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;
using IamTag = Amazon.IdentityManagement.Model.Tag;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sts;

/// <summary>sts.a-chained-session-outlasts-the-parent-role-and-expires-later-than-the-parent-session</summary>
[Category("AwsEvaluationSuite")]
public sealed class AChainedSessionOutlastsTheParentRoleAndExpiresLaterThanTheParentSession
{
    // AssumeRole's documented hard-floor minimum
    private const int ParentDurationS = 900;
    // the documented role-chaining maximum
    private const int ChildDurationS = 3600;
    private const double RevocationDeadlineS = 180.0;
    private const int FreezeReads = 3;
    private const string Succeeded = "<call succeeded>";

    /// <summary>
    /// A chained session is independent of its parent: its Expiration may land later than the parent's, and
    /// deleting the parent role leaves it working while the parent's S3 reads fail. Reference:
    /// https://docs.aws.amazon.com/STS/latest/APIReference/API_AssumeRole.html
    /// </summary>
    [Test]
    [DisplayName("sts.a-chained-session-outlasts-the-parent-role-and-expires-later-than-the-parent-session")]
    [KnownFidelityGap(FidelityGap.IamEnforcement, "S3 does not apply the caller's IAM policies: nor does it refuse the sessions of a deleted role")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sts = ctx.Sts;
        var iam = ctx.Iam;
        var s3 = ctx.S3;

        // The error code `fn` raises, or `_SUCCEEDED` (equal to no AWS code) when it succeeds.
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

        async Task<string> PollAllowed<T>(Func<Task<T>> fn, double timeoutS = 240.0, string what = "call")
        {
            return await Poll(() => ErrorCode(fn), c => c == Succeeded, timeoutS, intervalS: 3.0, description: $"{what} became permitted");
        }

        List<IamTag> TagsKv(string scenario)
        {
            return [new IamTag { Key = "sim2real:managed", Value = "true" }, new IamTag { Key = "sim2real", Value = scenario }];
        }

        var account = (await sts.GetCallerIdentityAsync(new GetCallerIdentityRequest())).Account;

        JsonNode? Trust(JsonNode? principalArn)
        {
            return new JsonObject
            {
                ["Version"] = "2012-10-17",
                ["Statement"] = new JsonArray(new JsonObject
                {
                    ["Effect"] = "Allow",
                    ["Principal"] = new JsonObject { ["AWS"] = principalArn?.DeepClone() },
                    ["Action"] = new JsonArray((JsonNode?)"sts:AssumeRole"),
                }),
            };
        }

        async Task DropRole(string roleName)
        {
            await foreach (var page in iam.Paginators.ListRolePolicies(new ListRolePoliciesRequest { RoleName = roleName }).Responses)
            {
                foreach (var pname in (page.PolicyNames ?? []))
                {
                    await iam.DeleteRolePolicyAsync(new DeleteRolePolicyRequest { RoleName = roleName, PolicyName = pname });
                }
            }

            await iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = roleName });
            await Poll(
                () => ErrorCode(() => iam.GetRoleAsync(new GetRoleRequest { RoleName = roleName })),
                c => c == "NoSuchEntity",
                timeoutS: 90.0,
                intervalS: 2.0,
                description: $"role {roleName} disappeared");
        }

        async Task DropRoleIfPresent(string roleName)
        {
            if (await ErrorCode(() => iam.GetRoleAsync(new GetRoleRequest { RoleName = roleName })) == "NoSuchEntity")
            {
                return;
            }

            await DropRole(roleName);
        }

        async Task DropBucket(string bucket)
        {
            await foreach (var page in s3.Paginators.ListObjectsV2(new ListObjectsV2Request { BucketName = bucket }).Responses)
            {
                foreach (var obj in (page.S3Objects ?? []))
                {
                    await s3.DeleteObjectAsync(new DeleteObjectRequest { BucketName = bucket, Key = obj.Key });
                }
            }

            await s3.DeleteBucketAsync(new DeleteBucketRequest { BucketName = bucket });
            await Poll(
                () => ErrorCode(() => s3.HeadBucketAsync(new HeadBucketRequest { BucketName = bucket })),
                code => code is "404" or "NoSuchBucket",
                timeoutS: 90.0,
                intervalS: 2.0,
                description: $"bucket {bucket} disappeared");
        }

        async Task<string> NewBucket(string scenario)
        {
            var bucket = FidelityContext.UniqueName("sim2real-behav-sts-");
            var paramsValue = new PutBucketRequest { BucketName = bucket };

            if (!string.IsNullOrEmpty(ctx.Region) && ctx.Region != "us-east-1")
            {
                paramsValue.BucketRegionName = ctx.Region;
            }

            await s3.PutBucketAsync(paramsValue);
            ctx.OnCleanup(() => DropBucket(bucket));
            await s3.PutBucketTaggingAsync(new PutBucketTaggingRequest { BucketName = bucket, TagSet = S3Tags(TagsKv(scenario)) });
            return bucket;
        }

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

        async Task WaitCredsActive(Credentials creds)
        {
            var probe = ctx.StsClient(credentials: creds);
            await Poll(
                () => ErrorCode(() => probe.GetCallerIdentityAsync(new GetCallerIdentityRequest())),
                c => c == Succeeded,
                timeoutS: 180.0,
                intervalS: 2.0,
                description: "temporary credentials became active");
        }

        var scenario = "sts-chained-session-independence";
        var bucket = await NewBucket(scenario);
        var key = "chained-session";
        var payload = "a-chained-session-is-its-own-credential"u8.ToArray();
        await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = key, InputStream = new MemoryStream(payload) });
        var objectArn = $"arn:aws:s3:::{bucket}/{key}";

        var childRoleName = FidelityContext.UniqueName("sim2real-behav-child-");
        var parentRoleName = FidelityContext.UniqueName("sim2real-behav-parent-");
        var parentRoleArn = $"arn:aws:iam::{account}:role/{parentRoleName}";

        // The parent can read the object too, so its liveness is probed with the same operation.
        var parentCreated = (await iam.CreateRoleAsync(new CreateRoleRequest
        {
            RoleName = parentRoleName,
            AssumeRolePolicyDocument = Dumps(Trust($"arn:aws:iam::{account}:root")),
            MaxSessionDuration = 3600,
            Tags = TagsKv(scenario),
        })).Role;
        ctx.OnCleanup(() => DropRoleIfPresent(parentRoleName));
        Ensure(
            parentCreated.Arn == parentRoleArn,
            $"the parent role's arn is not the one role B's trust policy was written for: expected {Py.Repr(parentRoleArn)}, got {Py.Repr(parentCreated.Arn)}");

        // IAM is eventually consistent about a new role ARN as a trust-policy principal: it answers
        // MalformedPolicyDocument ("Invalid principal in policy") for a role that exists.
        async Task<object?> TryCreateChild()
        {
            try
            {
                return (await iam.CreateRoleAsync(new CreateRoleRequest
                {
                    RoleName = childRoleName,
                    AssumeRolePolicyDocument = Dumps(Trust(parentRoleArn)),
                    MaxSessionDuration = 3600,
                    Tags = TagsKv(scenario),
                })).Role;
            }
            catch (AmazonServiceException exc)
            {
                var code = exc.ErrorCode;

                if (code != "MalformedPolicyDocument")
                {
                    throw;
                }

                return code;
            }
        }

        var childRoleArn = ((Role)(await Poll(
            TryCreateChild,
            r => r is Role,
            timeoutS: 120.0,
            intervalS: 3.0,
            description: $"role {parentRoleName} became usable as a trust-policy principal for {childRoleName}"))!).Arn;
        ctx.OnCleanup(() => DropRoleIfPresent(childRoleName));

        await iam.PutRolePolicyAsync(new PutRolePolicyRequest
        {
            RoleName = parentRoleName,
            PolicyName = "chain-and-read",
            PolicyDocument = Dumps(new JsonObject
            {
                ["Version"] = "2012-10-17",
                ["Statement"] = new JsonArray(
                    new JsonObject { ["Effect"] = "Allow", ["Action"] = "sts:AssumeRole", ["Resource"] = childRoleArn },
                    new JsonObject { ["Effect"] = "Allow", ["Action"] = "s3:GetObject", ["Resource"] = objectArn }),
            }),
        });
        await iam.PutRolePolicyAsync(new PutRolePolicyRequest
        {
            RoleName = childRoleName,
            PolicyName = "read-the-object",
            PolicyDocument = Dumps(new JsonObject
            {
                ["Version"] = "2012-10-17",
                ["Statement"] = new JsonArray(new JsonObject { ["Effect"] = "Allow", ["Action"] = "s3:GetObject", ["Resource"] = objectArn }),
            }),
        });

        var parent = await WaitAssumable(
            sts,
            parentRoleArn,
            FidelityContext.UniqueName("sim2real-behav-parent-sess-"),
            new AssumeRoleRequest { DurationSeconds = ParentDurationS });
        var parentCreds = ((AssumeRoleResponse)parent!).Credentials;
        var parentExpiration = At(parentCreds.Expiration);
        await WaitCredsActive(parentCreds);
        var parentS3 = ctx.S3Client(credentials: parentCreds);
        var parentSts = ctx.StsClient(credentials: parentCreds);
        await PollAllowed(
            () => parentS3.GetObjectAsync(new GetObjectRequest { BucketName = bucket, Key = key }),
            what: "the parent session reading the object");

        // Ask for the full 3600s chaining cap from a parent with at most _PARENT_DURATION_S left.
        var child = await WaitAssumable(
            parentSts,
            childRoleArn,
            FidelityContext.UniqueName("sim2real-behav-child-sess-"),
            new AssumeRoleRequest { DurationSeconds = ChildDurationS });
        var childCreds = ((AssumeRoleResponse)child!).Credentials;
        var childExpiration = At(childCreds.Expiration);
        await WaitCredsActive(childCreds);

        Ensure(
            ((AssumeRoleResponse)child!).AssumedRoleUser.Arn.StartsWith($"arn:aws:sts::{account}:assumed-role/{childRoleName}/", StringComparison.Ordinal),
            $"the chained session does not present as a session of the child role: expected an assumed-role arn for {childRoleName}, got {Py.Repr(((AssumeRoleResponse)child!).AssumedRoleUser.Arn)}");

        // The separation bound is derived from the two requested durations, with 60s of slack.
        var parentRemainingS = (parentExpiration.ToUnixTimeMilliseconds() / 1000.0) - FidelityTime.EpochSeconds();
        var separationS = (childExpiration.ToUnixTimeMilliseconds() / 1000.0) - (parentExpiration.ToUnixTimeMilliseconds() / 1000.0);
        var minimumSeparationS = (ChildDurationS - ParentDurationS) - 60;
        Ensure(
            separationS >= minimumSeparationS,
            $"the chained session's Expiration is not independent of its parent's: child expires {separationS:F0}s after the parent, expected at least {minimumSeparationS}s (child asked for {ChildDurationS}s, parent asked for {ParentDurationS}s and had {parentRemainingS:F0}s left when the child was minted)");
        Ensure(
            parentRemainingS <= ParentDurationS,
            $"the parent session has MORE than the {ParentDurationS}s it asked for remaining ({parentRemainingS:F0}s), so the separation above proves nothing about the child");

        var childS3 = ctx.S3Client(credentials: childCreds);
        await PollAllowed(
            () => childS3.GetObjectAsync(new GetObjectRequest { BucketName = bucket, Key = key }),
            what: "the chained session reading the object");
        var controlBytes = await S3Fidelity.GetBytes(childS3, bucket, key);
        Ensure(
            Py.Equal(controlBytes, payload),
            $"positive control: the chained session read the wrong bytes from s3://{bucket}/{key}: expected {Py.Repr(payload)}, got {Py.Repr(controlBytes)}");

        await DropRole(parentRoleName);

        // Barrier: the parent's own session fails, so the child's survival is not just propagation lag.
        await Poll(
            () => ErrorCode(() => parentS3.GetObjectAsync(new GetObjectRequest { BucketName = bucket, Key = key })),
            c => c == "InvalidAccessKeyId",
            RevocationDeadlineS,
            intervalS: 3.0,
            description: $"the parent session's GetObject began failing InvalidAccessKeyId after role {parentRoleName} was deleted");
        // STS's own AssumeRole does not re-check that the caller's source role still exists, so the
        // dead parent may keep minting sessions; a refusal is also accepted, but each minted session
        // must work.
        foreach (var attempt in Enumerable.Range(0, FreezeReads))
        {
            AssumeRoleResponse grandchild = default!;
            try
            {
                grandchild = await parentSts.AssumeRoleAsync(new AssumeRoleRequest
                {
                    RoleArn = childRoleArn,
                    RoleSessionName = FidelityContext.UniqueName("sim2real-behav-grandchild-sess-"),
                });
            }
            catch (AmazonServiceException)
            {
                break;
            }

            Ensure(
                grandchild.AssumedRoleUser.Arn.StartsWith($"arn:aws:sts::{account}:assumed-role/{childRoleName}/", StringComparison.Ordinal),
                $"attempt {attempt + 1} of {FreezeReads}: the dead parent session's AssumeRole did not mint a session of the child role: got {Py.Repr(grandchild.AssumedRoleUser.Arn)}");
            var grandchildCreds = grandchild.Credentials;
            await WaitCredsActive(grandchildCreds);
            var grandchildS3 = ctx.S3Client(credentials: grandchildCreds);
            var grandchildBytes = await S3Fidelity.GetBytes(grandchildS3, bucket, key);
            Ensure(
                Py.Equal(grandchildBytes, payload),
                $"attempt {attempt + 1} of {FreezeReads}: a session chained from the DEAD parent session (its own role already deleted) could not read s3://{bucket}/{key} through the child role: expected {Py.Repr(payload)}, got {Py.Repr(grandchildBytes)} -- AWS's own contract is that STS's AssumeRole does not re-check the caller's source role at call time");
        }

        // Repeated reads catch a target that invalidates lazily on a later call.
        foreach (var attempt in Enumerable.Range(0, FreezeReads))
        {
            var afterBytes = await S3Fidelity.GetBytes(childS3, bucket, key);
            Ensure(
                Py.Equal(afterBytes, payload),
                $"read {attempt + 1} of {FreezeReads} by the chained session returned the wrong bytes from s3://{bucket}/{key} after the PARENT role was deleted: expected {Py.Repr(payload)}, got {Py.Repr(afterBytes)} -- a chained session belongs to the child role, not to the session that minted it");
        }

        // Re-read the child's identity so survival cannot be a substituted principal.
        var childSts = ctx.StsClient(credentials: childCreds);
        var childIdentity = (await childSts.GetCallerIdentityAsync(new GetCallerIdentityRequest())).Arn;
        Ensure(
            childIdentity == ((AssumeRoleResponse)child!).AssumedRoleUser.Arn,
            $"the chained session's identity changed after the parent role was deleted: expected {Py.Repr(((AssumeRoleResponse)child!).AssumedRoleUser.Arn)}, got {Py.Repr(childIdentity)}");
        var terminal = await S3Fidelity.GetBytes(childS3, bucket, key);
        Ensure(
            Py.Equal(terminal, payload),
            $"the chained session could not read s3://{bucket}/{key} once its parent role was gone: expected {Py.Repr(payload)}, got {Py.Repr(terminal)}");
    }
}
