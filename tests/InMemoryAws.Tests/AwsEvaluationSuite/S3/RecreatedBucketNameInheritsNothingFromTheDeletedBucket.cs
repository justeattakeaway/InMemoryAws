// Translated from behavioral/s3/check_recreated_bucket_name_inherits_nothing_from_the_deleted_bucket.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Text.Json;
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.recreated-bucket-name-inherits-nothing-from-the-deleted-bucket</summary>
[Category("AwsEvaluationSuite")]
public sealed class RecreatedBucketNameInheritsNothingFromTheDeletedBucket
{
    private const string Check = "recreated-bucket-name-inherits-nothing-from-the-deleted-bucket";
    private const string Key = "ledger/entry.txt";
    private const string Unexpected = "expected a refusal, but the call succeeded";

    /// <summary>
    /// A deleted bucket cannot be undone: re-creating its name yields a new, empty bucket with
    /// none of the old versions, versioning, tags, policy, CORS or ownership setting.
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/userguide/GetStartedWithS3.html
    /// </summary>
    [Test]
    [DisplayName("s3.recreated-bucket-name-inherits-nothing-from-the-deleted-bucket")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = FidelityContext.UniqueName("sim2real-recreate-");

        await s3.PutBucketAsync(S3Fidelity.CreateBucketRequest(ctx, bucket));
        ctx.OnCleanup(() => S3Fidelity.EmptyAndDelete(s3, bucket));

        await S3Fidelity.SetVersioning(s3, bucket, VersionStatus.Enabled);
        await s3.PutBucketTaggingAsync(new PutBucketTaggingRequest
        {
            BucketName = bucket,
            TagSet = [new Tag { Key = "sim2real", Value = Check }, new Tag { Key = "tier", Value = "ledger" }],
        });
        await s3.PutBucketOwnershipControlsAsync(new PutBucketOwnershipControlsRequest
        {
            BucketName = bucket,
            OwnershipControls = new OwnershipControls { Rules = [new OwnershipControlsRule { ObjectOwnership = ObjectOwnership.ObjectWriter }] },
        });
        await s3.PutCORSConfigurationAsync(new PutCORSConfigurationRequest
        {
            BucketName = bucket,
            Configuration = new CORSConfiguration { Rules = [new CORSRule { AllowedMethods = ["GET"], AllowedOrigins = ["https://example.com"] }] },
        });
        var policy = JsonSerializer.Serialize(new
        {
            Version = "2012-10-17",
            Statement = new[]
            {
                new
                {
                    Sid = "OwnAccountRead",
                    Effect = "Allow",
                    Principal = new { AWS = $"arn:aws:iam::{ctx.Account}:root" },
                    Action = "s3:GetObject",
                    Resource = $"arn:aws:s3:::{bucket}/*",
                },
            },
        });
        await s3.PutBucketPolicyAsync(new PutBucketPolicyRequest { BucketName = bucket, Policy = policy });
        var first = (await Put(s3, bucket, "first entry")).VersionId;
        var second = (await Put(s3, bucket, "second entry")).VersionId;
        Ensure(first != second, $"two writes to a versioned key shared one VersionId {Py.Repr(first)}");

        // The old incarnation really carries the state the new one must not inherit.
        var listed = (await s3.ListVersionsAsync(new ListVersionsRequest { BucketName = bucket, Prefix = Key })).Versions ?? [];
        var listedIds = listed.Where(v => v.IsDeleteMarker != true).Select(v => v.VersionId).ToList();
        Ensure(listedIds.ToHashSet().SetEquals([first, second]), $"the versioned bucket listed {Py.Repr(listedIds)}, expected both writes");
        Ensure(await S3Fidelity.VersioningStatus(s3, bucket) == "Enabled", "versioning did not read back Enabled on the original bucket");
        var oldTags = await S3Fidelity.BucketTags(s3, bucket);
        Ensure(oldTags.GetValueOrDefault("tier") as string == "ledger", $"original bucket tags read back {Py.Repr(oldTags)}");
        var oldOwner = await Ownership(s3, bucket);
        Ensure(Py.Equal(oldOwner, new[] { "ObjectWriter" }), $"ownership read back {Py.Repr(oldOwner)}");
        var oldPolicy = await S3Fidelity.StoredPolicy(s3, bucket);
        var oldSids = (oldPolicy?["Statement"]?.AsArray() ?? []).Select(s => s?["Sid"]?.GetValue<string>()).ToList();
        Ensure(Py.Equal(oldSids, new[] { "OwnAccountRead" }), $"original bucket policy statements read back {Py.Repr(oldSids)}");
        var oldCors = (await s3.GetCORSConfigurationAsync(new GetCORSConfigurationRequest { BucketName = bucket })).Configuration?.Rules ?? [];
        var oldCorsView = oldCors.Select(r => (r.AllowedMethods, r.AllowedOrigins)).ToList();
        Ensure(
            Py.Equal(oldCorsView, new[] { (new[] { "GET" }, new[] { "https://example.com" }) }),
            $"original bucket CORS rules read back {Py.Repr(oldCorsView)}");

        await S3Fidelity.EmptyAndDelete(s3, bucket);
        var gone = await S3Fidelity.HeadBucketStatus(s3, bucket);
        Ensure(gone == 404, $"HeadBucket on the deleted bucket answered {Py.Repr(gone)}");

        // The name is released at once here, so the first CreateBucket succeeds (it never answers OperationAborted).
        await s3.PutBucketAsync(S3Fidelity.CreateBucketRequest(ctx, bucket));
        ctx.OnCleanup(() => S3Fidelity.EmptyAndDelete(s3, bucket));
        var back = await S3Fidelity.HeadBucketStatus(s3, bucket);
        Ensure(back == 200, $"HeadBucket on the re-created bucket never answered 200: last read {back}");

        var page = await s3.ListVersionsAsync(new ListVersionsRequest { BucketName = bucket });
        var leftover = (page.Versions ?? []).Select(v => v.VersionId).ToList();
        Ensure(leftover.Count == 0, $"the re-created bucket lists versions of the deleted one: {Py.Repr(leftover)}");
        var got = await S3Fidelity.ErrorPair(() => s3.GetObjectAsync(bucket, Key), Unexpected);
        Ensure(got == ("NoSuchKey", "The specified key does not exist."), $"reading the old key from the re-created bucket gave {S3Fidelity.Repr(got)}");
        var versioning = await S3Fidelity.VersioningStatus(s3, bucket);
        Ensure(versioning is null, $"the re-created bucket inherited versioning status {Py.Repr(versioning)}");
        got = await S3Fidelity.ErrorPair(() => s3.GetBucketTaggingAsync(new GetBucketTaggingRequest { BucketName = bucket }), Unexpected);
        Ensure(got == ("NoSuchTagSet", "The TagSet does not exist"), $"GetBucketTagging on the re-created bucket gave {S3Fidelity.Repr(got)}");

        // The .NET SDK answers GetBucketPolicy's 404 as an empty success; the refusal is read off the wire.
        var policyRefusal = await S3Fidelity.RawError(ctx, "GET", $"{bucket}?policy", Unexpected);
        got = (policyRefusal.Code, policyRefusal.Message);
        Ensure(got == ("NoSuchBucketPolicy", "The bucket policy does not exist"), $"GetBucketPolicy on the re-created bucket gave {S3Fidelity.Repr(got)}");
        got = await S3Fidelity.ErrorPair(() => s3.GetCORSConfigurationAsync(new GetCORSConfigurationRequest { BucketName = bucket }), Unexpected);
        Ensure(got == ("NoSuchCORSConfiguration", "The CORS configuration does not exist"), $"GetBucketCors on the re-created bucket gave {S3Fidelity.Repr(got)}");
        var owner = await Ownership(s3, bucket);
        Ensure(Py.Equal(owner, new[] { "BucketOwnerEnforced" }), $"the re-created bucket's ownership is {Py.Repr(owner)}, expected the default BucketOwnerEnforced");
    }

    private static Task<PutObjectResponse> Put(IAmazonS3 s3, string bucket, string body) =>
        s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = Key, ContentBody = body });

    private static async Task<List<string?>> Ownership(IAmazonS3 s3, string bucket) =>
        [.. ((await s3.GetBucketOwnershipControlsAsync(new GetBucketOwnershipControlsRequest { BucketName = bucket })).OwnershipControls.Rules ?? []).Select(r => r.ObjectOwnership?.Value)];
}
