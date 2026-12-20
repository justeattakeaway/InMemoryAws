// Translated from behavioral/s3/check_s3_inventory_destination_encryption_and_columnar_formats_read_back_per_configuration.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-inventory-destination-encryption-and-columnar-formats-read-back-per-configuration</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3InventoryDestinationEncryptionAndColumnarFormatsReadBackPerConfiguration
{
    private const string Check = "s3-inventory-destination-encryption-and-columnar-formats-read-back-per-configuration";

    /// <summary>
    /// Each inventory configuration reads back member by member as put, its destination format and
    /// SSE-S3, SSE-KMS or absent encryption kept apart from its neighbours' on Get and on List.
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/userguide/configure-inventory.html
    /// </summary>
    [Test]
    [DisplayName("s3.s3-inventory-destination-encryption-and-columnar-formats-read-back-per-configuration")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        // _report_key: the key is only named in S3 requests, so a well-formed key ARN stands in for it.
        const string partition = "aws";
        var keyArn = S3Fidelity.KmsKeyArn(ctx);
        var destination = await Bucket(ctx, s3, "sim2real-invdst-");
        var source = await Bucket(ctx, s3, "sim2real-invsrc-");
        var destArn = $"arn:{partition}:s3:::{destination}";

        var sseS3 = new Dictionary<string, object?>(StringComparer.Ordinal) { ["SSES3"] = new Dictionary<string, object?>(StringComparer.Ordinal) };
        var sseKms = new Dictionary<string, object?>(StringComparer.Ordinal) { ["SSEKMS"] = new Dictionary<string, object?>(StringComparer.Ordinal) { ["KeyId"] = keyArn } };
        var wanted = new List<(string Id, Dictionary<string, object?> Doc, InventoryConfiguration Configuration)>
        {
            Document("orc-sse-s3", destArn, "ORC", "weekly/orc", sseS3, ["Size", "StorageClass"], "logs/"),
            Document("parquet-sse-kms", destArn, "Parquet", "weekly/parquet", sseKms, ["ETag", "EncryptionStatus", "LastModifiedDate"], "data/"),
            Document("csv-plain", destArn, "CSV", "weekly/csv", null, ["Size"], "raw/"),
        };
        foreach (var (id, _, configuration) in wanted)
        {
            await S3Fidelity.PutInventory(s3, source, configuration, id);
        }

        foreach (var (id, doc, _) in wanted)
        {
            var stored = S3Fidelity.Boto(await S3Fidelity.GetInventory(s3, source, id));
            foreach (var (member, value) in doc)
            {
                var got = stored.GetValueOrDefault(member);
                Ensure(Py.Equal(got, value), $"{id}: {member} reads back as {Py.Repr(got)}, put as {Py.Repr(value)}");
            }

            var storedMembers = stored.Keys.Order(StringComparer.Ordinal).ToList();
            var docMembers = doc.Keys.Order(StringComparer.Ordinal).ToList();
            Ensure(storedMembers.SequenceEqual(docMembers), $"{id}: Get returned members {Py.Repr(storedMembers)}, put {Py.Repr(docMembers)}");
        }

        var listed = await S3Fidelity.InventoryById(s3, source);
        var listedIds = listed.Keys.Order(StringComparer.Ordinal).ToList();
        var wantedIds = wanted.Select(w => w.Id).Order(StringComparer.Ordinal).ToList();
        Ensure(listedIds.SequenceEqual(wantedIds), $"List returned ids {Py.Repr(listedIds)}, put {Py.Repr(wantedIds)}");
        foreach (var (id, doc, _) in wanted)
        {
            Ensure(Py.Equal(listed[id], doc), $"{id}: the List entry {Py.Repr(listed[id])} differs from {Py.Repr(doc)}");
        }
    }

    /// <summary><c>_bucket(ctx, s3, stem)</c>: a bucket of the check's own, emptied and deleted at the end.</summary>
    private static async Task<string> Bucket(FidelityContext ctx, IAmazonS3 s3, string stem)
    {
        var name = await S3Fidelity.CreateBucket(ctx, stem);
        await S3Fidelity.TagBucket(s3, name, Check);
        return name;
    }

    /// <summary>
    /// <c>_document(...)</c>: the configuration as boto3 sends it, and the same configuration as the
    /// .NET SDK's request model.
    /// </summary>
    private static (string Id, Dictionary<string, object?> Doc, InventoryConfiguration Configuration) Document(
        string id, string destArn, string format, string prefix, Dictionary<string, object?>? encryption, List<string> optional, string filterPrefix)
    {
        var destination = new Dictionary<string, object?>(StringComparer.Ordinal) { ["Bucket"] = destArn, ["Format"] = format, ["Prefix"] = prefix };
        var s3Destination = new InventoryS3BucketDestination { BucketName = destArn, InventoryFormat = new InventoryFormat(format), Prefix = prefix };
        if (encryption is not null)
        {
            destination["Encryption"] = encryption;
            s3Destination.InventoryEncryption = new InventoryEncryption
            {
                SSES3 = encryption.ContainsKey("SSES3") ? new SSES3() : null,
                SSEKMS = encryption.GetValueOrDefault("SSEKMS") is Dictionary<string, object?> kms ? new SSEKMS { KeyId = (string?)kms["KeyId"] } : null,
            };
        }

        var doc = new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["Id"] = id,
            ["IsEnabled"] = false,
            ["Destination"] = new Dictionary<string, object?>(StringComparer.Ordinal) { ["S3BucketDestination"] = destination },
            ["Filter"] = new Dictionary<string, object?>(StringComparer.Ordinal) { ["Prefix"] = filterPrefix },
            ["IncludedObjectVersions"] = "All",
            ["OptionalFields"] = optional.Select(o => (object?)o).ToList(),
            ["Schedule"] = new Dictionary<string, object?>(StringComparer.Ordinal) { ["Frequency"] = "Weekly" },
        };
        var configuration = new InventoryConfiguration
        {
            InventoryId = id,
            IsEnabled = false,
            Destination = new InventoryDestination { S3BucketDestination = s3Destination },
            InventoryFilter = new InventoryFilter { InventoryFilterPredicate = new InventoryPrefixPredicate(filterPrefix) },
            IncludedObjectVersions = InventoryIncludedObjectVersions.All,
            InventoryOptionalFields = [.. optional.Select(o => new InventoryOptionalField(o))],
            Schedule = new InventorySchedule { Frequency = InventoryFrequency.Weekly },
        };
        return (id, doc, configuration);
    }
}
