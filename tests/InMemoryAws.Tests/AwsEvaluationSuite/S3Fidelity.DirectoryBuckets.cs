using Amazon.S3;
using Amazon.S3.Model;

namespace InMemoryAws.Tests.AwsEvaluationSuite;

/// <summary>
/// More of what the directory bucket ports share: CreateBucket configurations other than the plain
/// single-zone one, the paginated ListDirectoryBuckets listing, and the checks' <c>_teardown</c>.
/// </summary>
public static partial class S3Fidelity
{
    /// <summary>
    /// A directory bucket's <c>CreateBucketConfiguration</c>: <c>{"Location": {"Type": locationType, "Name": zone},
    /// "Bucket": {"DataRedundancy": dataRedundancy, "Type": "Directory"}, "Tags": tags}</c>.
    /// </summary>
    public static PutBucketConfiguration DirectoryConfiguration(
        string zone,
        string locationType = "AvailabilityZone",
        string dataRedundancy = "SingleAvailabilityZone",
        IEnumerable<Tag>? tags = null)
    {
        var configuration = new PutBucketConfiguration
        {
            Location = new LocationInfo { Type = new LocationType(locationType), Name = zone },
            BucketInfo = new BucketInfo { DataRedundancy = new DataRedundancy(dataRedundancy), Type = BucketType.Directory },
        };
        if (tags is not null)
        {
            configuration.Tags = [.. tags];
        }

        return configuration;
    }

    /// <summary><c>s3.create_bucket(Bucket=name, CreateBucketConfiguration=configuration)</c>.</summary>
    public static Task<PutBucketResponse> CreateDirectoryBucketRaw(IAmazonS3 s3, string name, PutBucketConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(s3);
        return s3.PutBucketAsync(new PutBucketRequest { BucketName = name, UseClientRegion = false, PutBucketConfiguration = configuration });
    }

    /// <summary>Every directory bucket name ListDirectoryBuckets lists, every page of it.</summary>
    public static async Task<HashSet<string>> DirectoryBucketNames(IAmazonS3 s3)
    {
        ArgumentNullException.ThrowIfNull(s3);
        var names = new HashSet<string>(StringComparer.Ordinal);
        string? token = null;
        do
        {
            var page = await s3.ListDirectoryBucketsAsync(new ListDirectoryBucketsRequest { ContinuationToken = token });
            names.UnionWith((page.Buckets ?? []).Select(b => b.BucketName));
            token = page.ContinuationToken;
        }
        while (!string.IsNullOrEmpty(token));

        return names;
    }

    /// <summary>
    /// Polls ListDirectoryBuckets every two seconds until <paramref name="done"/> holds of its names or
    /// <paramref name="timeoutSeconds"/> pass, and returns the last listing.
    /// </summary>
    public static async Task<HashSet<string>> DirectoryBucketNamesUntil(IAmazonS3 s3, Func<HashSet<string>, bool> done, double timeoutSeconds)
    {
        ArgumentNullException.ThrowIfNull(done);
        var clock = FidelityTime.StartNew();
        while (true)
        {
            var names = await DirectoryBucketNames(s3);
            if (done(names) || clock.Elapsed.TotalSeconds > timeoutSeconds)
            {
                return names;
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }
    }

    /// <summary>
    /// The checks' <c>_teardown(lambda: s3.delete_bucket(Bucket=name), "NoSuchBucket", ...)</c>: deletes the
    /// bucket, taking only the named codes (<c>NoSuchBucket</c> by default) to mean it is already gone.
    /// </summary>
    public static Func<Task> DeleteBucketTeardown(IAmazonS3 s3, string bucket, params string[] notFound)
    {
        ArgumentNullException.ThrowIfNull(s3);
        var gone = notFound.Length == 0 ? ["NoSuchBucket"] : notFound;
        return async () =>
        {
            try
            {
                await s3.DeleteBucketAsync(bucket);
            }
            catch (AmazonS3Exception ex) when (gone.Contains(ex.ErrorCode, StringComparer.Ordinal))
            {
            }
        };
    }

    /// <summary>
    /// The checks' <c>_make_directory_bucket(ctx)</c>: a directory bucket named for a fresh
    /// <c>unique_name(prefix)</c> in the first of the region's zones (<c>ec2:DescribeAvailabilityZones</c>,
    /// sorted, at most <paramref name="zones"/> of them) that accepts one, emptied and deleted at cleanup.
    /// </summary>
    public static async Task<(string Bucket, string Zone)> FirstZoneDirectoryBucket(FidelityContext ctx, string prefix, int zones = int.MaxValue)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        return await CreateDirectoryBucket(
            ctx, ctx.S3Control, FidelityContext.UniqueName(prefix).ToLowerInvariant(), AvailabilityZoneIds(ctx).Order(StringComparer.Ordinal).Take(zones));
    }

    /// <summary>
    /// <c>f"{ctx.unique_name(prefix)}--{zone}--x-s3"</c> created as a directory bucket in the zone a check's
    /// table names for the region, emptied and deleted at cleanup.
    /// </summary>
    public static async Task<string> ZonalDirectoryBucket(FidelityContext ctx, string prefix, IReadOnlyDictionary<string, string> zoneByRegion)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        ArgumentNullException.ThrowIfNull(zoneByRegion);
        if (!zoneByRegion.TryGetValue(ctx.Region, out var zone))
        {
            throw FidelityAssert.Fail($"no S3 Express One Zone AZ ID is listed for region {Py.Repr(ctx.Region)}");
        }

        var name = $"{FidelityContext.UniqueName(prefix)}--{zone}--x-s3";
        await CreateDirectoryBucketRaw(ctx.S3Control, name, zone);
        ctx.OnCleanup(() => EmptyAndDeleteDirectoryBucket(ctx.S3Control, name));
        return name;
    }

    /// <summary><c>sorted(o["Key"] for page in list_objects_v2 pages for o in page.get("Contents", []))</c>.</summary>
    public static async Task<List<string>> SortedKeys(IAmazonS3 s3, string bucket) =>
        [.. (await S3CoreFidelity.ListAllKeys(s3, bucket)).Order(StringComparer.Ordinal)];

    /// <summary><c>(Key, Code, Message)</c> of each entry in a DeleteObjects answer's <c>Errors</c>, in order.</summary>
    public static List<(string? Key, string? Code, string? Message)> DeleteErrors(DeleteObjectsResponse response)
    {
        ArgumentNullException.ThrowIfNull(response);
        return [.. (response.DeleteErrors ?? []).Select(e => (e.Key, e.Code, e.Message))];
    }

    /// <summary><c>sorted(d["Key"] for d in answer.get("Deleted", []))</c>.</summary>
    public static List<string> DeletedKeys(DeleteObjectsResponse response)
    {
        ArgumentNullException.ThrowIfNull(response);
        return [.. (response.DeletedObjects ?? []).Select(d => d.Key).Order(StringComparer.Ordinal)];
    }

    /// <summary>
    /// <c>s3.delete_objects(Bucket=bucket, Delete={"Objects": objects})</c>: the answer, with its <c>Errors</c>
    /// (the .NET SDK raises <see cref="DeleteObjectsException"/> for an answer with errors; botocore returns it).
    /// </summary>
    public static async Task<DeleteObjectsResponse> DeleteObjectsAnswer(IAmazonS3 s3, string bucket, params KeyVersion[] objects)
    {
        ArgumentNullException.ThrowIfNull(s3);
        try
        {
            return await s3.DeleteObjectsAsync(new DeleteObjectsRequest { BucketName = bucket, Objects = [.. objects] });
        }
        catch (DeleteObjectsException ex)
        {
            return ex.Response;
        }
    }

    /// <summary>
    /// The multipart checks' cleanup <c>_abort(...)</c>: aborts the upload unless it completed or its bucket
    /// is gone (<c>NoSuchUpload</c>, <c>NoSuchBucket</c>).
    /// </summary>
    public static Func<Task> AbortUnlessGone(IAmazonS3 s3, string bucket, string key, string uploadId) => async () =>
    {
        try
        {
            await s3.AbortMultipartUploadAsync(bucket, key, uploadId);
        }
        catch (AmazonS3Exception ex) when (ex.ErrorCode is "NoSuchUpload" or "NoSuchBucket")
        {
        }
    };

    /// <summary><c>s3.upload_part(Bucket=bucket, Key=key, UploadId=uploadId, PartNumber=number, Body=body)["ETag"]</c>.</summary>
    public static async Task<string> UploadPartETag(IAmazonS3 s3, string bucket, string key, string uploadId, int number, byte[] body)
    {
        ArgumentNullException.ThrowIfNull(s3);
        var answer = await s3.UploadPartAsync(new UploadPartRequest
        {
            BucketName = bucket,
            Key = key,
            UploadId = uploadId,
            PartNumber = number,
            InputStream = new MemoryStream(body),
        });
        return answer.ETag;
    }

    /// <summary><c>s3.complete_multipart_upload(Bucket=bucket, Key=key, UploadId=uploadId, MultipartUpload={"Parts": parts})</c>.</summary>
    public static Task<CompleteMultipartUploadResponse> Complete(IAmazonS3 s3, string bucket, string key, string uploadId, params PartETag[] parts)
    {
        ArgumentNullException.ThrowIfNull(s3);
        return s3.CompleteMultipartUploadAsync(new CompleteMultipartUploadRequest { BucketName = bucket, Key = key, UploadId = uploadId, PartETags = [.. parts] });
    }

    /// <summary><c>UploadId -> Initiated</c> of every upload ListMultipartUploads lists (under <paramref name="prefix"/>), every page.</summary>
    public static async Task<Dictionary<string, DateTime?>> OpenUploads(IAmazonS3 s3, string bucket, string? prefix = null)
    {
        ArgumentNullException.ThrowIfNull(s3);
        var found = new Dictionary<string, DateTime?>(StringComparer.Ordinal);
        string? keyMarker = null;
        string? uploadIdMarker = null;
        while (true)
        {
            var page = await s3.ListMultipartUploadsAsync(new ListMultipartUploadsRequest
            {
                BucketName = bucket,
                Prefix = prefix,
                KeyMarker = keyMarker,
                UploadIdMarker = uploadIdMarker,
            });
            foreach (var upload in page.MultipartUploads ?? [])
            {
                found[upload.UploadId] = upload.Initiated;
            }

            if (page.IsTruncated != true)
            {
                return found;
            }

            keyMarker = page.NextKeyMarker;
            uploadIdMarker = page.NextUploadIdMarker;
        }
    }

    /// <summary>
    /// A customer managed KMS key's ARN, for a check that creates a key (<c>kms:CreateKey</c>) only to name
    /// it in S3 requests: the cloud models no KMS, so any well-formed key ARN stands in for it.
    /// </summary>
    public static string KmsKeyArn(FidelityContext ctx)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        return $"arn:aws:kms:{ctx.Region}:{ctx.Account}:key/{Guid.NewGuid()}";
    }

    /// <summary>
    /// <c>s3.put_bucket_encryption(Bucket=bucket, ServerSideEncryptionConfiguration={"Rules": [{"ApplyServerSideEncryptionByDefault":
    /// {"SSEAlgorithm": "aws:kms", "KMSMasterKeyID": keyArn}, "BucketKeyEnabled": True}]})</c>.
    /// </summary>
    public static Task<PutBucketEncryptionResponse> PutKmsDefaultEncryption(IAmazonS3 s3, string bucket, string keyArn)
    {
        ArgumentNullException.ThrowIfNull(s3);
        return s3.PutBucketEncryptionAsync(new PutBucketEncryptionRequest
        {
            BucketName = bucket,
            ServerSideEncryptionConfiguration = new ServerSideEncryptionConfiguration
            {
                ServerSideEncryptionRules =
                [
                    new ServerSideEncryptionRule
                    {
                        ServerSideEncryptionByDefault = new ServerSideEncryptionByDefault
                        {
                            ServerSideEncryptionAlgorithm = ServerSideEncryptionMethod.AWSKMS,
                            ServerSideEncryptionKeyManagementServiceKeyId = keyArn,
                        },
                        BucketKeyEnabled = true,
                    },
                ],
            },
        });
    }

    /// <summary><c>[(r["ApplyServerSideEncryptionByDefault"]["SSEAlgorithm"], ...["KMSMasterKeyID"]) for r in rules]</c> of the bucket's default encryption.</summary>
    public static async Task<List<(string? Algorithm, string? KmsKeyId)>> DefaultEncryptionRules(IAmazonS3 s3, string bucket)
    {
        ArgumentNullException.ThrowIfNull(s3);
        var configuration = (await s3.GetBucketEncryptionAsync(new GetBucketEncryptionRequest { BucketName = bucket })).ServerSideEncryptionConfiguration;
        return [.. (configuration?.ServerSideEncryptionRules ?? []).Select(r => (
            r.ServerSideEncryptionByDefault?.ServerSideEncryptionAlgorithm?.Value,
            r.ServerSideEncryptionByDefault?.ServerSideEncryptionKeyManagementServiceKeyId))];
    }

    /// <summary>
    /// <c>s3.create_bucket(Bucket=name, CreateBucketConfiguration=...)</c> for a single-zone directory bucket in
    /// <paramref name="zone"/>, sent raw (see <see cref="Raw"/>): the .NET SDK refuses, before sending, a
    /// directory bucket name that isn't a valid host name (a leading hyphen), which boto3 sends to S3.
    /// </summary>
    public static Task<(int Status, string? Code, string? Message)> CreateDirectoryBucketOnTheWire(FidelityContext ctx, string name, string zone) =>
        Raw(
            ctx,
            "PUT",
            "/" + Uri.EscapeDataString(name),
            $"<CreateBucketConfiguration xmlns=\"http://s3.amazonaws.com/doc/2006-03-01/\"><Location><Type>AvailabilityZone</Type><Name>{zone}</Name></Location>"
            + "<Bucket><DataRedundancy>SingleAvailabilityZone</DataRedundancy><Type>Directory</Type></Bucket></CreateBucketConfiguration>");
}
