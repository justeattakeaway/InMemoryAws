// Translated from behavioral/s3/check_inactive_access_key_is_refused.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.IdentityManagement;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;
using IamTag = Amazon.IdentityManagement.Model.Tag;
using S3Tag = Amazon.S3.Model.Tag;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.inactive-access-key-is-refused</summary>
[Category("AwsEvaluationSuite")]
public sealed class InactiveAccessKeyIsRefused
{
    private const string Check = "inactive-access-key-is-refused";

    private const string ObjectKey = "directory/known-file.txt";
    private static readonly byte[] ObjectBody = "readable by an active key only"u8.ToArray();
    // One deadline shared by every IAM-propagation wait in the check, so their sum stays bounded;
    // _budget_s caps it further by the run's remaining time.
    private const double PropagationDeadlineS = 240.0;
    private static readonly List<IamTag> Mark = [new IamTag { Key = "sim2real", Value = Check }];
    private const string SigMismatch = "The request signature we calculated does not match the signature you provided. Check your key and signing method.";
    private const string UnknownKeyMessage = "The AWS Access Key Id you provided does not exist in our records.";
    // AWS's published example secret access key (from its documentation); it belongs to no account.
    private const string WrongSecret = "wJalrXUtnFEMI/K7MDENG/bPxRfiCYEXAMPLEKEY";

    /// <summary>
    /// An Active access key reads the object; the same key id signed with a wrong secret is refused with
    /// SignatureDoesNotMatch, and once the key is set Inactive its GetObject is refused with
    /// InvalidAccessKeyId. Reference:
    /// https://docs.aws.amazon.com/IAM/latest/APIReference/API_UpdateAccessKey.html
    /// </summary>
    [Test]
    [DisplayName("s3.inactive-access-key-is-refused")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var iam = ctx.Iam;
        var bucket = await MakeBucket(ctx, s3);
        await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = ObjectKey, InputStream = new MemoryStream(ObjectBody) });

        var user = FidelityContext.UniqueName("sim2real-behav-inakey-u-");
        await iam.CreateUserAsync(new CreateUserRequest { UserName = user, Path = "/", Tags = Mark });
        ctx.OnCleanup(() => DeleteUserCompletely(iam, user));
        await iam.PutUserPolicyAsync(new PutUserPolicyRequest
        {
            UserName = user,
            PolicyName = "s3-get-object",
            PolicyDocument = Dumps(new JsonObject
            {
                ["Version"] = "2012-10-17",
                ["Statement"] = new JsonArray(new JsonObject
                {
                    ["Effect"] = "Allow",
                    ["Action"] = "s3:GetObject",
                    ["Resource"] = $"arn:aws:s3:::{bucket}/*",
                }),
            }),
        });
        var key1 = (await iam.CreateAccessKeyAsync(new CreateAccessKeyRequest { UserName = user })).AccessKey;
        var akid1 = key1.AccessKeyId;
        var client1 = ctx.S3Client(credentials: new BasicAWSCredentials(akid1, key1.SecretAccessKey));
        var deadline = FidelityTime.Monotonic() + BudgetS(ctx, PropagationDeadlineS);

        // POSITIVE CONTROL: the active key reads, so each refusal below is attributable to the secret
        // or to the key's status, not to a user, policy or key that has not propagated yet.
        await PollRead(ctx, client1, bucket, ObjectKey, ObjectBody, deadline);

        // NEGATIVE 1: the valid, active key id with a wrong secret -> SignatureDoesNotMatch.
        var wrong = ctx.S3Client(credentials: new BasicAWSCredentials(akid1, WrongSecret));
        var got = await Error(() => wrong.GetObjectAsync(new GetObjectRequest { BucketName = bucket, Key = ObjectKey }));
        Ensure(
            got == ("SignatureDoesNotMatch", SigMismatch),
            $"the wrong secret gave {Py.Repr(got)}, expected ('SignatureDoesNotMatch', {Py.Repr(SigMismatch)})");

        // NEGATIVE 2: deactivate the key -> InvalidAccessKeyId once the flip propagates.
        await iam.UpdateAccessKeyAsync(new UpdateAccessKeyRequest { UserName = user, AccessKeyId = akid1, Status = "Inactive" });
        await PollRefused(
            ctx,
            () => client1.GetObjectAsync(new GetObjectRequest { BucketName = bucket, Key = ObjectKey }),
            "InvalidAccessKeyId",
            UnknownKeyMessage,
            deadline,
            "an Inactive access key's GetObject");
    }

    /// <summary>
    /// Call fn(); return the ClientError (Code, Message). An unexpected success raises.
    /// </summary>
    private static async Task<(string, string)> Error(Func<Task<GetObjectResponse>> fn)
    {
        GetObjectResponse result = default!;
        try
        {
            result = await fn();
        }
        catch (AmazonServiceException exc)
        {
            return (exc.ErrorCode, exc.Message);
        }

        throw Fail($"expected the call to be refused, but it succeeded with HTTP {Py.Str(Status(result))}");
    }

    /// <summary>
    /// The HTTP status of a successful SDK response (never the whole response).
    /// </summary>
    private static int Status(GetObjectResponse response)
    {
        return (int)response.HttpStatusCode;
    }

    /// <summary>
    /// A poll's timeout: cap_s, bounded by the run's remaining time less 5 s so the poll fails with its own
    /// message.
    /// </summary>
    private static double BudgetS(FidelityContext ctx, double capS)
    {
        double? left = ctx.TimeLeftSeconds;
        return left is null ? capS : Math.Max(1.0, Math.Min(capS, left!.Value - 5.0));
    }

    /// <summary>
    /// True when the run's remaining time, not the wait's own deadline, ended a capped wait.
    /// </summary>
    private static bool BudgetSpent(FidelityContext ctx)
    {
        double? left = ctx.TimeLeftSeconds;
        return left is not null && left <= 6.0;
    }

    /// <summary>
    /// Poll GetObject until it returns `body`; raise at `deadline` (TimeoutError when the run budget, not
    /// the propagation deadline, ended the wait). A brand-new IAM user, key, or inline policy is eventually
    /// consistent and exposes no condition to poll, so the first successful read is the only observable and
    /// it is retried, not slept on.
    /// </summary>
    private static async Task PollRead(FidelityContext ctx, AmazonS3Client client, string bucket, string key, byte[] body, double deadline)
    {
        string? last = null;

        while (FidelityTime.Monotonic() < deadline)
        {
            try
            {
                var got = await S3Fidelity.GetBytes(client, bucket, key);

                if (Py.Equal(got, body))
                {
                    return;
                }

                last = $"body {Py.Repr(got)}";
            }
            catch (AmazonServiceException exc)
            {
                last = exc.ErrorCode;

                if (last is not ("AccessDenied" or "InvalidAccessKeyId" or "SignatureDoesNotMatch"))
                {
                    throw;
                }
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(2.0));
        }

        if (BudgetSpent(ctx))
        {
            throw Fail($"the active key's read of {Py.Repr(key)}: the run budget ended first; not graded");
        }

        throw Fail($"the active key never read {Py.Repr(key)} before the propagation deadline; last observation {last}");
    }

    /// <summary>
    /// Poll fn() until it is refused with exactly (`code`, `message`); raise at `deadline` (TimeoutError
    /// when the run budget ended the wait). Tolerates the call still succeeding while a status change
    /// propagates.
    /// </summary>
    private static async Task PollRefused(FidelityContext ctx, Func<Task<GetObjectResponse>> fn, string code, string message, double deadline, string reason)
    {
        string? last = null;

        while (FidelityTime.Monotonic() < deadline)
        {
            try
            {
                last = $"succeeded with HTTP {Py.Str(Status(await fn()))}";
            }
            catch (AmazonServiceException exc)
            {
                var got = (exc.ErrorCode, exc.Message);

                if (got == (code, message))
                {
                    return;
                }

                last = Py.Repr(got);
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(2.0));
        }

        if (BudgetSpent(ctx))
        {
            throw Fail($"{reason}: the run budget ended first; not graded");
        }

        throw Fail(
            $"{reason}: not refused with {Py.Repr(code)} {Py.Repr(message)} before the propagation deadline; last observation {last}");
    }

    /// <summary>
    /// Delete the user's keys and inline policies, then the user; NotFound means already gone.
    /// </summary>
    private static async Task DeleteUserCompletely(AmazonIdentityManagementServiceClient iam, string user)
    {
        try
        {
            foreach (var meta in ((await iam.ListAccessKeysAsync(new ListAccessKeysRequest { UserName = user })).AccessKeyMetadata ?? []))
            {
                await Ignore(
                    () => iam.DeleteAccessKeyAsync(new DeleteAccessKeyRequest { UserName = user, AccessKeyId = meta.AccessKeyId }),
                    "NoSuchEntity",
                    "NoSuchEntityException");
            }

            foreach (var name in ((await iam.ListUserPoliciesAsync(new ListUserPoliciesRequest { UserName = user })).PolicyNames ?? []))
            {
                await Ignore(
                    () => iam.DeleteUserPolicyAsync(new DeleteUserPolicyRequest { UserName = user, PolicyName = name }),
                    "NoSuchEntity",
                    "NoSuchEntityException");
            }

            await iam.DeleteUserAsync(new DeleteUserRequest { UserName = user });
        }
        catch (AmazonServiceException exc)
        {
            if (exc.ErrorCode is not ("NoSuchEntity" or "NoSuchEntityException"))
            {
                throw;
            }
        }
    }

    /// <summary>
    /// Empty the bucket, then delete it; a NoSuchBucket is treated as already gone.
    /// </summary>
    private static async Task Purge(AmazonS3Client s3, string bucket)
    {
        try
        {
            await foreach (var page in s3.Paginators.ListObjectsV2(new ListObjectsV2Request { BucketName = bucket }).Responses)
            {
                foreach (var entry in (page.S3Objects ?? []))
                {
                    await s3.DeleteObjectAsync(new DeleteObjectRequest { BucketName = bucket, Key = entry.Key });
                }
            }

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

    /// <summary>
    /// Create a private, tagged bucket of this check's own and register its teardown.
    /// </summary>
    private static async Task<string> MakeBucket(FidelityContext ctx, AmazonS3Client s3)
    {
        var name = FidelityContext.UniqueName("sim2real-behav-inakey-");
        var paramsValue = new PutBucketRequest { BucketName = name };

        if (ctx.Region != "us-east-1")
        {
            paramsValue.BucketRegionName = ctx.Region;
        }

        await s3.PutBucketAsync(paramsValue);
        ctx.OnCleanup(() => Purge(s3, name));
        await s3.PutBucketTaggingAsync(new PutBucketTaggingRequest { BucketName = name, TagSet = [new S3Tag { Key = "sim2real", Value = Check }] });
        return name;
    }
}
