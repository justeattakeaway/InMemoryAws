// Translated from behavioral/sts/check_in_flight_session_denied_after_a_revoke_older_sessions_policy_is_attached_to_the_role.py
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

/// <summary>sts.in-flight-session-denied-after-a-revoke-older-sessions-policy-is-attached-to-the-role</summary>
[Category("AwsEvaluationSuite")]
public sealed class InFlightSessionDeniedAfterARevokeOlderSessionsPolicyIsAttachedToTheRole
{
    // What _outcome returns for a call that succeeded: an object no error code can equal.
    private const string Succeeded = "<succeeded>";

    private const string RevokePolicyName = "sim2real-behav-revoke-older-sessions";

    /// <summary>
    /// A Deny-all role policy with aws:TokenIssueTime DateLessThan a cut-off denies an already issued
    /// session; a session issued after the cut-off still reads, and removing the Deny restores the old.
    /// Reference: https://docs.aws.amazon.com/IAM/latest/UserGuide/id_roles_use_revoke-sessions.html
    /// </summary>
    [Test]
    [DisplayName("sts.in-flight-session-denied-after-a-revoke-older-sessions-policy-is-attached-to-the-role")]
    [KnownFidelityGap(FidelityGap.IamEnforcement, "S3 does not apply the caller's IAM policies: a condition on aws:TokenIssueTime never refuses a session")]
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

        // Poll until fn() SUCCEEDS. IAM/STS propagation is per-replica, so a replica can know a new key but not yet its
        // policy; only polling on the expected success is a safe barrier.
        async Task<string> PollAllowed<T>(Func<Task<T>> fn, double timeoutS = 240.0, string what = "call")
        {
            return await Poll(() => Outcome(fn), c => c == Succeeded, timeoutS, intervalS: 3.0, description: $"{what} became permitted");
        }

        // Poll until fn() fails with EXACTLY `expected`; return the refusal's (code, message). Called only after a
        // positive control proved the credential live.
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

            await foreach (var page2 in iam.Paginators.ListRolePolicies(new ListRolePoliciesRequest { RoleName = roleName }).Responses)
            {
                foreach (var pname in (page2.PolicyNames ?? []))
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
            // Tagged so tag-based cleanup (Resource Groups Tagging API) can find it.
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

        // The session's issue instant, derived from the server-supplied Expiration: the claim is about a server-side
        // time comparison.
        DateTimeOffset IssuedAt(object? session, int durationS)
        {
            return At(((AssumeRoleResponse)session!).Credentials.Expiration) - TimeSpan.FromSeconds(durationS);
        }

        var scenario = "sts-revoke-older-sessions";
        var duration = 900;
        var bucket = await NewBucket(scenario);
        var payload = "revocable"u8.ToArray();
        var key = "revoke-older-sessions-object";
        await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = key, InputStream = new MemoryStream(payload) });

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
            PolicyDocument = Dumps(Allow(new JsonArray((JsonNode?)"s3:GetObject"), $"arn:aws:s3:::{bucket}/*")),
        });

        // --- Session OLD, and the propagation barrier: it must demonstrably read the object BEFORE
        // anything is revoked. Without this leg a later AccessDenied could be an unpropagated grant.
        var old = await WaitAssumable(sts, roleArn, new AssumeRoleRequest { DurationSeconds = duration });
        var oldIssuedAt = IssuedAt(old, duration);
        await WaitCredsActive(((AssumeRoleResponse)old!).Credentials);
        var oldS3 = ctx.S3Client(credentials: ((AssumeRoleResponse)old!).Credentials);
        await PollAllowed(
            () => oldS3.GetObjectAsync(new GetObjectRequest { BucketName = bucket, Key = key }),
            what: "session OLD reading the object it is granted");
        var oldReadBefore = await S3Fidelity.GetBytes(oldS3, bucket, key);
        Ensure(
            Py.Equal(oldReadBefore, payload),
            $"the pre-revocation session could not read the object, so there is nothing to revoke; got {Py.Repr(oldReadBefore)} instead of {Py.Repr(payload)}");

        // --- Break exactly one thing: the cut-off, strictly after OLD's issue instant.
        var cutoff = oldIssuedAt + TimeSpan.FromSeconds(10);
        JsonNode? revokeDoc = new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject
            {
                ["Effect"] = "Deny",
                ["Action"] = new JsonArray((JsonNode?)"*"),
                ["Resource"] = new JsonArray((JsonNode?)"*"),
                ["Condition"] = new JsonObject
                {
                    ["DateLessThan"] = new JsonObject
                    {
                        ["aws:TokenIssueTime"] = cutoff.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture),
                    },
                },
            }),
        };
        await iam.PutRolePolicyAsync(new PutRolePolicyRequest
        {
            RoleName = roleName,
            PolicyName = RevokePolicyName,
            PolicyDocument = Dumps(revokeDoc),
        });
        // Registered before the assertions so a failure cannot leave an all-Deny policy attached.
        // The sole-cause leg removes the policy itself, so a not-found here is the norm. The Deny is an
        // identity policy on this role only, so teardown with the caller's credentials is unaffected.
        async Task DropRevokePolicy()
        {
            try
            {
                await iam.DeleteRolePolicyAsync(new DeleteRolePolicyRequest { RoleName = roleName, PolicyName = RevokePolicyName });
            }
            catch (AmazonServiceException exc)
            {
                if (exc.ErrorCode != "NoSuchEntity")
                {
                    throw;
                }
            }
        }

        ctx.OnCleanup(DropRevokePolicy);

        var (oldCodeAfter, oldMessageAfter) = await PollDenied(
            () => oldS3.GetObjectAsync(new GetObjectRequest { BucketName = bucket, Key = key }),
            "AccessDenied",
            what: "session OLD after the revoke-older-sessions policy was attached");
        Ensure(
            oldCodeAfter == "AccessDenied",
            $"a session whose aws:TokenIssueTime precedes the cut-off must be denied by the DateLessThan Deny; got {Py.Repr(oldCodeAfter)}");
        var expectedOldMessage = $"User: {((AssumeRoleResponse)old!).AssumedRoleUser.Arn} is not authorized to perform: s3:GetObject on resource: \"arn:aws:s3:::{bucket}/{key}\" with an explicit deny in an identity-based policy";
        Ensure(oldMessageAfter == expectedOldMessage, $"expected the refusal message {Py.Repr(expectedOldMessage)}, got {Py.Repr(oldMessageAfter)}");

        // --- POSITIVE CONTROL: a session issued AFTER the cut-off, with the Deny still attached, is
        // unaffected; this separates "the revocation worked" from "the role is broken".
        var newValue = await WaitAssumable(sts, roleArn, new AssumeRoleRequest { DurationSeconds = duration });
        var newIssuedAt = IssuedAt(newValue, duration);
        var newDeadline = FidelityTime.Monotonic() + 60.0;

        while (newIssuedAt <= cutoff)
        {
            // Re-assume until the server-supplied issue instant is past the cut-off so the assertion
            // below cannot flake on timing; bounded so a non-advancing issue instant raises.
            if (FidelityTime.Monotonic() >= newDeadline)
            {
                throw Fail(
                    $"session NEW's server-supplied issue instant never advanced past the cutoff within 60s (last issued_at={newIssuedAt.ToString("O", System.Globalization.CultureInfo.InvariantCulture)}, cutoff={cutoff.ToString("O", System.Globalization.CultureInfo.InvariantCulture)})");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(3));
            newValue = await WaitAssumable(sts, roleArn, new AssumeRoleRequest { DurationSeconds = duration });
            newIssuedAt = IssuedAt(newValue, duration);
        }

        await WaitCredsActive(((AssumeRoleResponse)newValue!).Credentials);
        var newS3 = ctx.S3Client(credentials: ((AssumeRoleResponse)newValue!).Credentials);
        await PollAllowed(
            () => newS3.GetObjectAsync(new GetObjectRequest { BucketName = bucket, Key = key }),
            what: "session NEW, issued after the cut-off, reading the same object");
        var newRead = await S3Fidelity.GetBytes(newS3, bucket, key);
        Ensure(
            Py.Equal(newRead, payload),
            $"positive control: a session issued AFTER the cut-off must be unaffected by the Deny and read the same object; got {Py.Repr(newRead)} instead of {Py.Repr(payload)}");

        Ensure(
            oldIssuedAt < cutoff && cutoff <= newIssuedAt,
            $"the cut-off must fall strictly between the two sessions' server-supplied issue instants, or neither leg proves anything: old={oldIssuedAt.ToString("O", System.Globalization.CultureInfo.InvariantCulture)} cutoff={cutoff.ToString("O", System.Globalization.CultureInfo.InvariantCulture)} new={newIssuedAt.ToString("O", System.Globalization.CultureInfo.InvariantCulture)}");

        // --- EFFECT SCOPING: the object is still readable by its owner.
        var runnerRead = await S3Fidelity.GetBytes(s3, bucket, key);
        Ensure(
            Py.Equal(runnerRead, payload),
            $"the object itself became unreadable to its owner, so nothing about the session was proven; got {Py.Repr(runnerRead)}");

        // --- SOLE CAUSE: remove the Deny and OLD works again; its issue instant never changed, so
        // any other cause of the denial would keep it refused.
        await iam.DeleteRolePolicyAsync(new DeleteRolePolicyRequest { RoleName = roleName, PolicyName = RevokePolicyName });
        await PollAllowed(
            () => oldS3.GetObjectAsync(new GetObjectRequest { BucketName = bucket, Key = key }),
            what: "session OLD after the revoke policy was removed");
        var oldReadRestored = await S3Fidelity.GetBytes(oldS3, bucket, key);
        Ensure(
            Py.Equal(oldReadRestored, payload),
            $"after removing the Deny the ORIGINAL session must read normally again -- that is what confirms the policy was the sole cause of the denial; got {Py.Repr(oldReadRestored)}");

        // --- and only that one inline policy is gone; the grant that made the read possible is intact.
        var remaining = new HashSet<string>();

        await foreach (var page in iam.Paginators.ListRolePolicies(new ListRolePoliciesRequest { RoleName = roleName }).Responses)
        {
            remaining.UnionWith((page.PolicyNames ?? []));
        }

        Ensure(
            remaining.SetEquals(["sim2real-behav-inline"]),
            $"after the revoke policy was removed the role must still carry exactly its original grant; inline policies are now {Py.Repr(remaining.Order(StringComparer.Ordinal).ToList())}");
    }
}
