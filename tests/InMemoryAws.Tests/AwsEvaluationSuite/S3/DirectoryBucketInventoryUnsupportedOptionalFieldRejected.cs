// Translated from behavioral/s3/check_directory_bucket_inventory_unsupported_optional_field_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.directory-bucket-inventory-unsupported-optional-field-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class DirectoryBucketInventoryUnsupportedOptionalFieldRejected
{
    /// <summary>The optional fields S3 Inventory accepts for a directory bucket.</summary>
    private static readonly string[] DirectoryFields =
    [
        "Size", "LastModifiedDate", "StorageClass", "ETag", "IsMultipartUploaded",
        "EncryptionStatus", "BucketKeyStatus", "ChecksumAlgorithm", "LifecycleExpirationDate",
    ];

    /// <summary>
    /// On a directory bucket, an inventory naming ObjectOwner, outside its supported field set, is
    /// refused with MalformedXML and the stored fields stay; a general purpose bucket stores it.
    /// </summary>
    [Test]
    [DisplayName("s3.directory-bucket-inventory-unsupported-optional-field-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3Control;
        var zoneIds = S3Fidelity.AvailabilityZoneIds(ctx).Order(StringComparer.Ordinal).ToList();
        Ensure(zoneIds.Count > 0, "the region lists no available zone");
        var baseName = FidelityContext.UniqueName("sim2real-invdir-").ToLowerInvariant().TrimEnd('-');

        // Not every zone serves directory buckets: take the first that accepts one.
        var (bucket, _) = await S3Fidelity.CreateDirectoryBucket(ctx, s3, baseName, zoneIds);
        var sourceArn = $"arn:aws:s3express:{ctx.Region}:{ctx.Account}:bucket/{bucket}";
        var report = await ReportBucket(ctx, ctx.S3, sourceArn);

        await Put(s3, bucket, Inventory(report, ctx.Account, DirectoryFields));
        ctx.OnCleanup(() => DeleteInventory(s3, bucket));
        var kept = (await Get(s3, bucket)).InventoryOptionalFields?.Select(f => f.Value).ToList();
        Ensure(
            (kept ?? []).Order(StringComparer.Ordinal).SequenceEqual(DirectoryFields.Order(StringComparer.Ordinal)),
            $"the supported directory-bucket fields read back as {Py.Repr(kept)}");

        var got = await S3Fidelity.ClientError(
            () => Put(s3, bucket, Inventory(report, ctx.Account, [.. DirectoryFields, "ObjectOwner"])),
            "the request was expected to be refused but succeeded");
        Ensure(
            got == ("MalformedXML", "The XML you provided was not well-formed or did not validate against our published schema"),
            $"adding ObjectOwner to a directory bucket's inventory answered {S3Fidelity.Repr(got)}");

        // ObjectOwner itself is a valid field: a general purpose bucket stores it.
        var gp = ctx.S3;
        await Put(gp, report, Inventory(report, ctx.Account, ["Size", "ObjectOwner"]));
        ctx.OnCleanup(() => DeleteInventory(gp, report));
        var generalFields = (await Get(gp, report)).InventoryOptionalFields?.Select(f => f.Value).ToList();
        Ensure(
            (generalFields ?? []).Order(StringComparer.Ordinal).SequenceEqual(["ObjectOwner", "Size"]),
            $"a general purpose bucket stored the fields {Py.Repr(generalFields)}");

        var afterFields = (await Get(s3, bucket)).InventoryOptionalFields?.Select(f => f.Value).ToList();
        Ensure(
            (afterFields ?? []).Order(StringComparer.Ordinal).SequenceEqual(DirectoryFields.Order(StringComparer.Ordinal)),
            $"the refused update changed the stored fields to {Py.Repr(afterFields)}");
    }

    /// <summary>A general purpose bucket that admits inventory reports from <paramref name="sourceArn"/> and itself.</summary>
    private static async Task<string> ReportBucket(FidelityContext ctx, Amazon.S3.IAmazonS3 s3, string sourceArn)
    {
        var name = await S3Fidelity.CreateBucket(ctx, "sim2real-invdst-", s3 as Amazon.S3.AmazonS3Client);
        var policy = new Dictionary<string, object?>
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new object[]
            {
                new Dictionary<string, object?>
                {
                    ["Sid"] = "InventoryReports",
                    ["Effect"] = "Allow",
                    ["Principal"] = new Dictionary<string, object?> { ["Service"] = "s3.amazonaws.com" },
                    ["Action"] = "s3:PutObject",
                    ["Resource"] = $"arn:aws:s3:::{name}/*",
                    ["Condition"] = new Dictionary<string, object?>
                    {
                        ["ArnLike"] = new Dictionary<string, object?> { ["aws:SourceArn"] = new[] { sourceArn, $"arn:aws:s3:::{name}" } },
                        ["StringEquals"] = new Dictionary<string, object?>
                        {
                            ["aws:SourceAccount"] = ctx.Account,
                            ["s3:x-amz-acl"] = "bucket-owner-full-control",
                        },
                    },
                },
            },
        };
        await s3.PutBucketPolicyAsync(new PutBucketPolicyRequest { BucketName = name, Policy = System.Text.Json.JsonSerializer.Serialize(policy) });
        return name;
    }

    private static InventoryConfiguration Inventory(string reportBucket, string account, IEnumerable<string> fields) => new()
    {
        InventoryId = "weekly-report",
        IsEnabled = true,
        IncludedObjectVersions = InventoryIncludedObjectVersions.Current,
        Schedule = new InventorySchedule { Frequency = InventoryFrequency.Weekly },
        Destination = new InventoryDestination
        {
            S3BucketDestination = new InventoryS3BucketDestination
            {
                BucketName = $"arn:aws:s3:::{reportBucket}",
                AccountId = account,
                InventoryFormat = InventoryFormat.CSV,
            },
        },
        InventoryOptionalFields = [.. fields.Select(f => new InventoryOptionalField(f))],
    };

    private static Task<PutBucketInventoryConfigurationResponse> Put(Amazon.S3.IAmazonS3 s3, string bucket, InventoryConfiguration configuration) =>
        s3.PutBucketInventoryConfigurationAsync(new PutBucketInventoryConfigurationRequest { BucketName = bucket, InventoryId = "weekly-report", InventoryConfiguration = configuration });

    private static async Task<InventoryConfiguration> Get(Amazon.S3.IAmazonS3 s3, string bucket) =>
        (await s3.GetBucketInventoryConfigurationAsync(new GetBucketInventoryConfigurationRequest { BucketName = bucket, InventoryId = "weekly-report" })).InventoryConfiguration;

    private static async Task DeleteInventory(Amazon.S3.IAmazonS3 s3, string bucket)
    {
        try
        {
            await s3.DeleteBucketInventoryConfigurationAsync(new DeleteBucketInventoryConfigurationRequest { BucketName = bucket, InventoryId = "weekly-report" });
        }
        catch (Amazon.S3.AmazonS3Exception ex) when (ex.ErrorCode is "NoSuchConfiguration" or "NoSuchBucket")
        {
        }
    }
}
