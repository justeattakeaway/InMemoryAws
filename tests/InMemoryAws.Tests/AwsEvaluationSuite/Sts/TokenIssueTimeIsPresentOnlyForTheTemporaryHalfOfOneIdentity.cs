// Translated from behavioral/sts/check_token_issue_time_is_present_only_for_the_temporary_half_of_one_identity.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using Amazon.S3.Model;
using Amazon.SecurityToken.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;
using IamTag = Amazon.IdentityManagement.Model.Tag;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sts;

/// <summary>sts.token-issue-time-is-present-only-for-the-temporary-half-of-one-identity</summary>
[Category("AwsEvaluationSuite")]
public sealed class TokenIssueTimeIsPresentOnlyForTheTemporaryHalfOfOneIdentity
{
    private const double PropagationDeadlineS = 240.0;
    // What _error_code returns when the call succeeds: equal to no AWS error code.
    private const string Succeeded = "<call succeeded>";

    /// <summary>
    /// A `Null aws:TokenIssueTime` condition admits an IAM user's long-term key and refuses that same
    /// user's GetSessionToken credentials, and flipping the Null value reverses both outcomes, because the
    /// key is present only for temporary credentials.
    /// </summary>
    [Test]
    [DisplayName("sts.token-issue-time-is-present-only-for-the-temporary-half-of-one-identity")]
    [KnownFidelityGap(FidelityGap.IamEnforcement, "S3 does not apply the caller's IAM policies: a condition on aws:TokenIssueTime never refuses GetObject")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sts = ctx.Sts;
        var iam = ctx.Iam;
        var s3 = ctx.S3;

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

        // Bounded poll to a condition. RAISES on deadline miss -- never a bare sleep.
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

        async Task<string> PollAllowed<T>(Func<Task<T>> fn, double timeoutS = PropagationDeadlineS, string what = "call")
        {
            return await Poll(() => ErrorCode(fn), c => c == Succeeded, timeoutS, intervalS: 3.0, description: $"{what} became permitted");
        }

        // Poll until fn() fails with EXACTLY `expected`. Only ever called after a positive control on the same wiring
        // has proven the read reachable, so an over-permissive target never reaches the condition and the deadline miss
        // IS the verdict.
        async Task<string> PollDenied<T>(Func<Task<T>> fn, string expected, double timeoutS = PropagationDeadlineS, string what = "call")
        {
            return await Poll(
                () => ErrorCode(fn),
                c => c == expected,
                timeoutS,
                intervalS: 3.0,
                description: $"{what} became refused with {expected}");
        }

        List<IamTag> TagsKv(string scenario)
        {
            return [new IamTag { Key = "sim2real:managed", Value = "true" }, new IamTag { Key = "sim2real", Value = scenario }];
        }

        async Task DropUser(string userName)
        {
            await foreach (var page in iam.Paginators.ListUserPolicies(new ListUserPoliciesRequest { UserName = userName }).Responses)
            {
                foreach (var pname in (page.PolicyNames ?? []))
                {
                    await iam.DeleteUserPolicyAsync(new DeleteUserPolicyRequest { UserName = userName, PolicyName = pname });
                }
            }

            await foreach (var page in iam.Paginators.ListAccessKeys(new ListAccessKeysRequest { UserName = userName }).Responses)
            {
                foreach (var meta in (page.AccessKeyMetadata ?? []))
                {
                    await iam.DeleteAccessKeyAsync(new DeleteAccessKeyRequest { UserName = userName, AccessKeyId = meta.AccessKeyId });
                }
            }

            await iam.DeleteUserAsync(new DeleteUserRequest { UserName = userName });
            await Poll(
                () => ErrorCode(() => iam.GetUserAsync(new GetUserRequest { UserName = userName })),
                c => c == "NoSuchEntity",
                timeoutS: 90.0,
                intervalS: 2.0,
                description: $"user {userName} disappeared");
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

        async Task WaitCredsActive(AWSCredentials creds)
        {
            // GetCallerIdentity needs no permissions, so it is the one safe liveness probe for
            // credentials whose permissions are deliberately narrow.
            var probe = ctx.StsClient(credentials: creds);
            await Poll(
                () => ErrorCode(() => probe.GetCallerIdentityAsync(new GetCallerIdentityRequest())),
                c => c == Succeeded,
                timeoutS: 180.0,
                intervalS: 2.0,
                description: "credentials became active");
        }

        var scenario = "sts-token-issue-time-presence";
        var bucket = await NewBucket(scenario);
        var key = "token-issue-time";
        var payload = "is-the-token-issue-time-key-in-the-request-context"u8.ToArray();
        await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = key, InputStream = new MemoryStream(payload) });
        var objectArn = $"arn:aws:s3:::{bucket}/{key}";

        var userName = FidelityContext.UniqueName("sim2real-behav-tit-");
        await iam.CreateUserAsync(new CreateUserRequest { UserName = userName, Tags = TagsKv(scenario) });
        ctx.OnCleanup(() => DropUser(userName));
        var policyName = "token-issue-time-gate";

        // The user's ONLY Allow, gated on whether aws:TokenIssueTime is absent ("true") or present ("false");
        // sts:GetSessionToken is granted unconditionally either way.
        async Task PutUserPolicy(JsonNode? nullValue)
        {
            await iam.PutUserPolicyAsync(new PutUserPolicyRequest
            {
                UserName = userName,
                PolicyName = policyName,
                PolicyDocument = Dumps(new JsonObject
                {
                    ["Version"] = "2012-10-17",
                    ["Statement"] = new JsonArray(
                        new JsonObject
                        {
                            ["Effect"] = "Allow",
                            ["Action"] = "s3:GetObject",
                            ["Resource"] = objectArn,
                            ["Condition"] = new JsonObject { ["Null"] = new JsonObject { ["aws:TokenIssueTime"] = nullValue?.DeepClone() } },
                        },
                        new JsonObject { ["Effect"] = "Allow", ["Action"] = "sts:GetSessionToken", ["Resource"] = "*" }),
                }),
            });
        }

        // Gate pointing at absent: only long-term credentials may read.
        await PutUserPolicy("true");
        var longTerm = (await iam.CreateAccessKeyAsync(new CreateAccessKeyRequest { UserName = userName })).AccessKey;
        var longTermCreds = new BasicAWSCredentials(longTerm.AccessKeyId, longTerm.SecretAccessKey);
        await WaitCredsActive(longTermCreds);
        var longTermS3 = ctx.S3Client(credentials: longTermCreds);
        var longTermSts = ctx.StsClient(credentials: longTermCreds);

        async Task<GetObjectResponse> LongTermRead()
        {
            return await longTermS3.GetObjectAsync(new GetObjectRequest { BucketName = bucket, Key = key });
        }

        // Positive control and propagation barrier: the long-term key reads because
        // aws:TokenIssueTime is absent for it.
        await PollAllowed(LongTermRead, what: $"long-term key of {userName} GetObject under Null aws:TokenIssueTime=true");
        var controlBytes = await S3Fidelity.ReadBody(await LongTermRead());
        Ensure(
            Py.Equal(controlBytes, payload),
            $"positive control read wrong bytes from s3://{bucket}/{key}: expected {Py.Repr(payload)}, got {Py.Repr(controlBytes)}");

        var sessionCreds = (await longTermSts.GetSessionTokenAsync(new GetSessionTokenRequest { DurationSeconds = 900 })).Credentials;
        await WaitCredsActive(sessionCreds);
        var sessionS3 = ctx.S3Client(credentials: sessionCreds);
        var sessionSts = ctx.StsClient(credentials: sessionCreds);

        async Task<GetObjectResponse> SessionRead()
        {
            return await sessionS3.GetObjectAsync(new GetObjectRequest { BucketName = bucket, Key = key });
        }

        // Both callers must be the same principal, so only temporariness explains the outcomes.
        var longTermIdentity = await longTermSts.GetCallerIdentityAsync(new GetCallerIdentityRequest());
        var sessionIdentity = await sessionSts.GetCallerIdentityAsync(new GetCallerIdentityRequest());
        var account = (await sts.GetCallerIdentityAsync(new GetCallerIdentityRequest())).Account;
        Ensure(
            longTermIdentity.Account == account,
            $"the IAM user this check created does not resolve to the account the harness is leased: expected {Py.Repr(account)}, got {Py.Repr(longTermIdentity.Account)}");
        Ensure(
            sessionIdentity.Arn == longTermIdentity.Arn,
            $"GetSessionToken changed the caller arn, so the two halves are not one identity: long-term {Py.Repr(longTermIdentity.Arn)} vs session {Py.Repr(sessionIdentity.Arn)}");
        Ensure(
            sessionIdentity.UserId == longTermIdentity.UserId,
            $"GetSessionToken changed aws:userid, so the two halves are not one identity: long-term {Py.Repr(longTermIdentity.UserId)} vs session {Py.Repr(sessionIdentity.UserId)}");
        Ensure(
            !string.IsNullOrEmpty(sessionCreds.SessionToken),
            "GetSessionToken returned credentials with no SessionToken, so there is no temporary half to compare against");

        // The same policy that admitted the long-term key refuses the temporary credentials.
        await PollDenied(
            SessionRead,
            "AccessDenied",
            what: $"GetSessionToken credentials of {userName} GetObject under Null aws:TokenIssueTime=true");

        // The refusal also holds through a different operation on the same object.
        string? headMessage = null;
        string headCode = "";
        try
        {
            await sessionS3.GetObjectMetadataAsync(new GetObjectMetadataRequest { BucketName = bucket, Key = key });
            (headCode, headMessage) = (Succeeded, null);
        }
        catch (AmazonServiceException exc)
        {
            headCode = exc.ErrorCode;
            headMessage = exc.Message;
        }

        // A HEAD refusal carries no body; botocore reports the status and its reason phrase.
        Ensure(
            headCode == "403",
            $"HeadObject on s3://{bucket}/{key} was not refused for the temporary credentials while the only Allow required aws:TokenIssueTime to be absent: expected 403, got {Py.Repr(headCode)}");
        Ensure(headMessage == "Forbidden", headMessage ?? "");

        await PutUserPolicy("false");

        await PollAllowed(SessionRead, what: $"GetSessionToken credentials of {userName} GetObject under Null aws:TokenIssueTime=false");
        // The long-term key is now refused, so the flip was evaluated, not merely more permissive.
        await PollDenied(LongTermRead, "AccessDenied", what: $"long-term key of {userName} GetObject under Null aws:TokenIssueTime=false");

        var terminal = await S3Fidelity.ReadBody(await SessionRead());
        Ensure(
            Py.Equal(terminal, payload),
            $"the temporary credentials read the wrong bytes from s3://{bucket}/{key} once the gate required aws:TokenIssueTime to be present: expected {Py.Repr(payload)}, got {Py.Repr(terminal)}");
    }
}
