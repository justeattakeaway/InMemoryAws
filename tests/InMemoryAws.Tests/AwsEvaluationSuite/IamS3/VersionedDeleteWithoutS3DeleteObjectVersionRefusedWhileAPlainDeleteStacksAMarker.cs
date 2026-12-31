// Translated from behavioral/iam__s3/check_versioned_delete_without_s3_delete_object_version_refused_while_a_plain_delete_stacks_a_marker.py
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

namespace InMemoryAws.Tests.AwsEvaluationSuite.IamS3;

/// <summary>iam__s3.versioned-delete-without-s3-delete-object-version-refused-while-a-plain-delete-stacks-a-marker</summary>
[Category("AwsEvaluationSuite")]
public sealed class VersionedDeleteWithoutS3DeleteObjectVersionRefusedWhileAPlainDeleteStacksAMarker
{
    private const string Check = "versioned-delete-without-s3-delete-object-version-refused-while-a-plain-delete-stacks-a-marker";

    private const string Key = "test-data.json";
    private static readonly byte[] Body = "{\"message\": \"Profile access test file\", \"testData\": {\"id\": 1, \"status\": \"active\"}}"u8.ToArray();

    private static readonly List<IamTag> Tags =
    [
        new IamTag { Key = "sim2real:managed", Value = "true" },
        new IamTag { Key = "sim2real", Value = Check },
    ];

    /// <summary>
    /// On a versioned bucket a user granted s3:DeleteObject but not s3:DeleteObjectVersion cannot delete a
    /// version by id. Its plain delete only stacks a delete marker, so the prior version stays recoverable
    /// until s3:DeleteObjectVersion is granted.
    /// </summary>
    [Test]
    [DisplayName("iam__s3.versioned-delete-without-s3-delete-object-version-refused-while-a-plain-delete-stacks-a-marker")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var iam = ctx.Iam;
        var bucket = await MakeBucket(ctx, s3, "sim2real-bap-", versioned: true);
        var v1 = (await s3.PutObjectAsync(new PutObjectRequest
        {
            BucketName = bucket,
            Key = Key,
            InputStream = new MemoryStream(Body),
            ContentType = "application/json",
        })).VersionId;
        var (dev, devArn) = await MintUser(ctx, iam, "sim2real-bap-dev-");
        var key = await MintKey(ctx, iam, dev);
        var asDev = ctx.S3Client(credentials: new BasicAWSCredentials(key.AccessKeyId, key.SecretAccessKey));

        JsonNode? Policy<T>(T actions)
        {
            return new JsonObject
            {
                ["Version"] = "2012-10-17",
                ["Statement"] = new JsonArray(new JsonObject
                {
                    ["Sid"] = "DevObjectAccess",
                    ["Effect"] = "Allow",
                    ["Principal"] = new JsonObject { ["AWS"] = devArn },
                    ["Action"] = ToJson(actions),
                    ["Resource"] = $"arn:aws:s3:::{bucket}/*",
                }),
            };
        }

        List<string> baseValue = ["s3:GetObject", "s3:GetObjectVersion", "s3:DeleteObject"];
        await PutBucketPolicy(s3, bucket, Policy(baseValue));
        var seen = await Poll(
            () => Signed(
                async () => await S3Fidelity.ReadBody(await asDev.GetObjectAsync(new GetObjectRequest
                {
                    BucketName = bucket,
                    Key = Key,
                    VersionId = v1,
                }))),
            r => r.Code == "OK",
            timeoutS: 240,
            intervalS: 5,
            description: "the bucket policy admits the user's versioned GetObject");
        Ensure(Py.Equal(seen, ("OK", Body)), $"the user must read the first version's bytes; got {Py.Repr(seen)}");

        var refused = await Signed(() => asDev.DeleteObjectAsync(new DeleteObjectRequest { BucketName = bucket, Key = Key, VersionId = v1 }));
        var want = ("AccessDenied", $"User: {devArn} is not authorized to perform: s3:DeleteObjectVersion on resource: \"arn:aws:s3:::{bucket}/{Key}\" because no identity-based policy allows the s3:DeleteObjectVersion action");
        Ensure(Py.Equal(refused, want), $"a delete naming a VersionId must be refused {Py.Repr(want)}; got {Py.Repr(refused)}");
        var kept = await S3Fidelity.ReadBody(await s3.GetObjectAsync(new GetObjectRequest { BucketName = bucket, Key = Key, VersionId = v1 }));
        Ensure(Py.Equal(kept, Body), $"the refused delete must leave the version readable; got {Py.Repr(kept)}");

        var (code, answer) = await Signed(() => asDev.DeleteObjectAsync(new DeleteObjectRequest { BucketName = bucket, Key = Key }));
        Ensure(code == "OK", $"a plain DeleteObject by the granted user must succeed; got {Py.Repr(code)} {Py.Repr(answer)}");
        var plain = (DeleteObjectResponse)answer!;
        Ensure(
            plain.DeleteMarker == "true",
            $"on a versioned bucket a plain delete adds a delete marker; got DeleteMarker={Py.Repr(plain.DeleteMarker)}");
        var hidden = await Error(() => s3.GetObjectAsync(new GetObjectRequest { BucketName = bucket, Key = Key }));
        Ensure(
            hidden == ("NoSuchKey", "The specified key does not exist."),
            $"behind a delete marker the key must read as absent; got {Py.Repr(hidden)}");
        var listed = await s3.ListVersionsAsync(new ListVersionsRequest { BucketName = bucket, Prefix = Key });
        List<(bool, bool)> versions = (listed.Versions ?? []).Where(v => v.IsDeleteMarker != true).Select(v => (v.VersionId == v1, v.IsLatest!.Value)).ToList();
        var markers = (listed.Versions ?? []).Where(v => v.IsDeleteMarker == true).Select(m => (m.VersionId == plain.VersionId, m.IsLatest!.Value)).ToList();
        Ensure(
            versions.SequenceEqual([(true, false)]) && markers.SequenceEqual([(true, true)]),
            $"the first version must survive as noncurrent under one latest delete marker; got versions {Py.Repr(versions)}, markers {Py.Repr(markers)}");

        await PutBucketPolicy(s3, bucket, Policy((List<string>)[.. baseValue, .. new List<string> { "s3:DeleteObjectVersion" }]));
        var done = await Poll(
            () => Signed(() => asDev.DeleteObjectAsync(new DeleteObjectRequest { BucketName = bucket, Key = Key, VersionId = v1 })),
            r => r.Code == "OK",
            timeoutS: 240,
            intervalS: 5,
            description: "the granted s3:DeleteObjectVersion admits the identical delete");
        Ensure(
            ((DeleteObjectResponse)done.Result!).VersionId == v1,
            "the identical versioned delete must report the version it removed; got a different id");
        var gone = await Error(() => s3.GetObjectAsync(new GetObjectRequest { BucketName = bucket, Key = Key, VersionId = v1 }));
        Ensure(
            gone == ("NoSuchVersion", "The specified version does not exist."),
            $"the permanently deleted version must no longer be readable; got {Py.Repr(gone)}");
    }

    /// <summary>
    /// The (code, message) of the ClientError fn() raises; an unexpected success raises.
    /// </summary>
    private static Task<(string Code, string Message)> Error<T>(Func<Task<T>> fn) =>
        IamFidelity.Error(fn, result => $"real AWS refuses this call, but it succeeded and returned {Py.Repr(result)}");

    /// <summary>
    /// Bounded poll on an observable condition; raises on timeout.
    /// </summary>
    private static async Task<T> Poll<T>(Func<Task<T>> probe, Func<T, bool> predicate, double timeoutS, double intervalS, string description)
    {
        var deadline = FidelityTime.Monotonic() + timeoutS;
        T last = default!;

        while (FidelityTime.Monotonic() < deadline)
        {
            last = await probe();

            if (predicate(last))
            {
                return last;
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(intervalS));
        }

        throw Fail($"{description} not met within {timeoutS}s; last {Py.Repr(last)}");
    }

    /// <summary>
    /// A tagged bucket with every Block Public Access flag on; its teardown is registered at once.
    /// </summary>
    private static async Task<string> MakeBucket(FidelityContext ctx, AmazonS3Client s3, string prefix, bool versioned = false)
    {
        var bucket = FidelityContext.UniqueName(prefix);
        var kwargs = new PutBucketRequest { BucketName = bucket };
        // us-east-1 is named only because CreateBucket refuses a LocationConstraint there.
        if (ctx.Region != "us-east-1")
        {
            kwargs.BucketRegionName = ctx.Region;
        }

        await s3.PutBucketAsync(kwargs);
        ctx.OnCleanup(() => EmptyAndDeleteBucket(s3, bucket));
        await s3.PutBucketTaggingAsync(new PutBucketTaggingRequest { BucketName = bucket, TagSet = S3Tags(Tags) });
        await s3.PutPublicAccessBlockAsync(new PutPublicAccessBlockRequest
        {
            BucketName = bucket,
            PublicAccessBlockConfiguration = new PublicAccessBlockConfiguration
            {
                BlockPublicAcls = true,
                IgnorePublicAcls = true,
                BlockPublicPolicy = true,
                RestrictPublicBuckets = true,
            },
        });

        if (versioned)
        {
            await s3.PutBucketVersioningAsync(new PutBucketVersioningRequest
            {
                BucketName = bucket,
                VersioningConfig = new S3BucketVersioningConfig { Status = "Enabled" },
            });
        }

        return bucket;
    }

    /// <summary>
    /// Delete every object version and delete marker, then the bucket; raise unless already gone.
    /// </summary>
    private static async Task EmptyAndDeleteBucket(AmazonS3Client s3, string bucket)
    {
        await S3Fidelity.EmptyAndDelete(s3, bucket);
    }

    /// <summary>
    /// Create one tagged IAM user with no policy and register its teardown. Returns (name, arn).
    /// </summary>
    private static async Task<(string, string)> MintUser(FidelityContext ctx, AmazonIdentityManagementServiceClient iam, string prefix)
    {
        var name = FidelityContext.UniqueName(prefix);
        var arn = (await iam.CreateUserAsync(new CreateUserRequest { UserName = name, Tags = Tags })).User.Arn;
        ctx.OnCleanup(() => DropUser(iam, name));
        return (name, arn);
    }

    /// <summary>
    /// Remove what makes DeleteUser raise DeleteConflict, then the user; raise unless already gone.
    /// </summary>
    private static async Task DropUser(AmazonIdentityManagementServiceClient iam, string name)
    {
        try
        {
            foreach (var k in ((await iam.ListAccessKeysAsync(new ListAccessKeysRequest { UserName = name })).AccessKeyMetadata ?? []))
            {
                await iam.DeleteAccessKeyAsync(new DeleteAccessKeyRequest { UserName = name, AccessKeyId = k.AccessKeyId });
            }

            foreach (var p in ((await iam.ListUserPoliciesAsync(new ListUserPoliciesRequest { UserName = name })).PolicyNames ?? []))
            {
                await iam.DeleteUserPolicyAsync(new DeleteUserPolicyRequest { UserName = name, PolicyName = p });
            }

            foreach (var g in ((await iam.ListGroupsForUserAsync(new ListGroupsForUserRequest { UserName = name })).Groups ?? []))
            {
                await iam.RemoveUserFromGroupAsync(new RemoveUserFromGroupRequest { GroupName = g.GroupName, UserName = name });
            }

            await iam.DeleteUserAsync(new DeleteUserRequest { UserName = name });
        }
        catch (AmazonServiceException exc)
        {
            if (exc.ErrorCode != "NoSuchEntity")
            {
                throw;
            }
        }
    }

    /// <summary>
    /// Attach a policy, retrying only MalformedPolicy while freshly created principals propagate.
    /// </summary>
    private static async Task PutBucketPolicy(AmazonS3Client s3, string bucket, JsonNode? document, int timeoutS = 120, int intervalS = 4)
    {
        var deadline = FidelityTime.Monotonic() + timeoutS;
        var body = Dumps(document);

        while (true)
        {
            try
            {
                await s3.PutBucketPolicyAsync(new PutBucketPolicyRequest { BucketName = bucket, Policy = body });
                return;
            }
            catch (AmazonServiceException exc)
            {
                if (exc.ErrorCode != "MalformedPolicy" || FidelityTime.Monotonic() >= deadline)
                {
                    throw;
                }

                await FidelityTime.Delay(TimeSpan.FromSeconds(intervalS));
            }
        }
    }

    /// <summary>
    /// An access key for `user`; deleted on cleanup before the user (LIFO).
    /// </summary>
    private static async Task<AccessKey> MintKey(FidelityContext ctx, AmazonIdentityManagementServiceClient iam, string user)
    {
        var key = (await iam.CreateAccessKeyAsync(new CreateAccessKeyRequest { UserName = user })).AccessKey;

        async Task Drop()
        {
            try
            {
                await iam.DeleteAccessKeyAsync(new DeleteAccessKeyRequest { UserName = user, AccessKeyId = key.AccessKeyId });
            }
            catch (AmazonServiceException exc)
            {
                if (exc.ErrorCode != "NoSuchEntity")
                {
                    throw;
                }
            }
        }

        ctx.OnCleanup(Drop);
        return key;
    }

    /// <summary>
    /// ("OK", result) or (code, message) for a call signed with a fresh key. Only InvalidAccessKeyId, which
    /// S3 answers until the new key replicates, is retried.
    /// </summary>
    private static async Task<(string Code, object? Result)> Signed<T>(Func<Task<T>> fn, int timeoutS = 240, int intervalS = 3)
    {
        var deadline = FidelityTime.Monotonic() + timeoutS;

        while (true)
        {
            AmazonServiceException err = default!;
            try
            {
                return ("OK", await fn());
            }
            catch (AmazonServiceException exc)
            {
                err = exc;
            }

            if (err.ErrorCode != "InvalidAccessKeyId")
            {
                return (err.ErrorCode, err.Message);
            }

            if (FidelityTime.Monotonic() >= deadline)
            {
                throw Fail($"the minted access key was still unknown to S3 after {timeoutS}s");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(intervalS));
        }
    }
}
