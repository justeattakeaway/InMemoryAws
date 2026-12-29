using InMemoryAws.S3.Model;

namespace InMemoryAws.S3;

/// <summary>A bucket's default encryption, and the encryption types it blocks.</summary>
internal sealed partial class InternalS3Client
{
    private static readonly string[] SseAlgorithms = ["AES256", "aws:kms", "aws:kms:dsse"];

    /// <summary>
    /// Refuses an object write's <c>x-amz-server-side-encryption</c> that names no algorithm S3 has,
    /// in the case S3 spells it (<c>aes256</c> is not <c>AES256</c>).
    /// </summary>
    private static void CheckServerSideEncryptionHeader(string? algorithm)
    {
        if (algorithm is not null && Array.IndexOf(SseAlgorithms, algorithm) < 0)
        {
            throw S3Errors.InvalidArgument("The encryption method specified is not supported", "x-amz-server-side-encryption", algorithm);
        }
    }

    /// <summary>
    /// Refuses an object write that names a KMS key (<c>x-amz-server-side-encryption-aws-kms-key-id</c>)
    /// without asking for SSE-KMS or DSSE-KMS in <c>x-amz-server-side-encryption</c>: the key id alone
    /// selects no encryption.
    /// </summary>
    private static void CheckKmsKeyIdHeader(string? algorithm, string? kmsKeyId)
    {
        if (kmsKeyId is not null && algorithm is not ("aws:kms" or "aws:kms:dsse"))
        {
            throw S3Errors.InvalidArgument(
                "Server Side Encryption with AWS KMS managed key requires HTTP header x-amz-server-side-encryption : aws:kms",
                "x-amz-server-side-encryption",
                algorithm ?? "null");
        }
    }

    /// <summary>
    /// Sets the bucket's default encryption. A rule that names no <c>BlockedEncryptionTypes</c> keeps
    /// the bucket's current block on SSE-C uploads.
    /// </summary>
    public override PutBucketEncryptionOutput PutBucketEncryption(PutBucketEncryptionRequest request)
    {
        // Exactly one rule: none, or two, is MalformedXML.
        var rules = request.ServerSideEncryptionConfiguration?.Rules;
        if (rules is null || rules.Count != 1)
        {
            throw S3Errors.MalformedXml();
        }

        foreach (var rule in rules)
        {
            var algorithm = rule.ApplyServerSideEncryptionByDefault?.SSEAlgorithm;
            if (algorithm is not null && Array.IndexOf(SseAlgorithms, algorithm) < 0)
            {
                throw S3Errors.MalformedXml();
            }

            if (rule.ApplyServerSideEncryptionByDefault?.KMSMasterKeyID is not null && algorithm is not ("aws:kms" or "aws:kms:dsse"))
            {
                throw S3Errors.InvalidArgument("a KMSMasterKeyID is not applicable if the default sse algorithm is not aws:kms or aws:kms:dsse");
            }

            if (rule.BlockedEncryptionTypes?.EncryptionType is { } types && types.Exists(t => t is not ("SSE-C" or "NONE")))
            {
                throw S3Errors.MalformedXml();
            }
        }

        lock (Store.Gate)
        {
            var bucket = GetBucket(request.Bucket);
            CheckDirectoryDefaultKey(bucket, rules);
            var blocksSseC = bucket.BlocksSseC;
            bucket.Encryption = new ServerSideEncryptionConfiguration
            {
                Rules = [.. rules.Select(rule => new ServerSideEncryptionRule
                {
                    ApplyServerSideEncryptionByDefault = rule.ApplyServerSideEncryptionByDefault,
                    BucketKeyEnabled = rule.BucketKeyEnabled ?? false,
                    BlockedEncryptionTypes = rule.BlockedEncryptionTypes ?? BlockedTypes(blocksSseC),
                })],
            };
            return new PutBucketEncryptionOutput();
        }
    }

    /// <summary>The bucket's default encryption: S3's default (SSE-S3, SSE-C blocked) until one is set.</summary>
    public override GetBucketEncryptionOutput GetBucketEncryption(GetBucketEncryptionRequest request)
    {
        lock (Store.Gate)
        {
            var bucket = GetBucket(request.Bucket);
            return new GetBucketEncryptionOutput
            {
                ServerSideEncryptionConfiguration = bucket.Encryption ?? new ServerSideEncryptionConfiguration
                {
                    Rules =
                    [
                        new ServerSideEncryptionRule
                        {
                            ApplyServerSideEncryptionByDefault = new ServerSideEncryptionByDefault { SSEAlgorithm = "AES256" },
                            BucketKeyEnabled = false,
                            BlockedEncryptionTypes = BlockedTypes(blocksSseC: true),
                        },
                    ],
                },
            };
        }
    }

    /// <summary>Returns the bucket to S3's default encryption.</summary>
    public override DeleteBucketEncryptionOutput DeleteBucketEncryption(DeleteBucketEncryptionRequest request)
    {
        lock (Store.Gate)
        {
            var bucket = GetBucket(request.Bucket);
            bucket.Encryption = null;
            return new DeleteBucketEncryptionOutput();
        }
    }

    /// <summary>The encryption a write that names none gets from the bucket's default; null for S3's default (SSE-S3).</summary>
    private static ServerSideEncryptionByDefault? DefaultEncryption(S3Bucket bucket) =>
        bucket.Encryption?.Rules?.FirstOrDefault()?.ApplyServerSideEncryptionByDefault;

    /// <summary>
    /// True when the bucket's SSE-KMS default uses an S3 Bucket Key; null otherwise. A default whose
    /// Bucket Key is off gives its objects none to report (no <c>BucketKeyEnabled</c>), not false.
    /// </summary>
    private static bool? DefaultBucketKey(S3Bucket bucket) =>
        DefaultEncryption(bucket)?.SSEAlgorithm is "aws:kms" or "aws:kms:dsse" && bucket.Encryption!.Rules![0].BucketKeyEnabled == true ? true : null;

    /// <summary>
    /// The S3 Bucket Key a write naming SSE-KMS without <c>x-amz-server-side-encryption-bucket-key-enabled</c>
    /// gets: the bucket's own Bucket Key setting (true, or none to report).
    /// </summary>
    private static bool? NamedKmsBucketKey(S3Bucket bucket, string requested) =>
        requested is "aws:kms" or "aws:kms:dsse" && bucket.Encryption?.Rules?.FirstOrDefault()?.BucketKeyEnabled == true ? true : null;

    /// <summary>An object's S3 Bucket Key as S3 reports it: one that is off, even by a request's own header, is not reported at all.</summary>
    private static bool? ReportedBucketKey(bool? bucketKey) => bucketKey == true ? true : null;

    private static BlockedEncryptionTypes BlockedTypes(bool blocksSseC) =>
        new() { EncryptionType = [blocksSseC ? "SSE-C" : "NONE"] };
}
