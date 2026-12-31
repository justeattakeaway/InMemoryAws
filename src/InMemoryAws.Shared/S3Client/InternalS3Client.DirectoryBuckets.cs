#pragma warning disable CA1822 // The partial methods are declared on the instance.
using System.Net;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using InMemoryAws.S3.Model;

namespace InMemoryAws.S3;

/// <summary>
/// S3 Express One Zone directory buckets: creating and listing them, the sessions their data plane is
/// signed with (CreateSession), appends (<c>WriteOffsetBytes</c>), and the rules a directory bucket
/// imposes on listings and copies.
/// </summary>
internal sealed partial class InternalS3Client
{
    /// <summary>How long a session's credentials last: five minutes, as S3 Express mints them.</summary>
    private static readonly TimeSpan SessionLifetime = TimeSpan.FromMinutes(5);

    /// <summary>The Availability Zone ids of each region that offer S3 Express One Zone.</summary>
    private static readonly Dictionary<string, string[]> ExpressZones = new(StringComparer.Ordinal)
    {
        ["us-east-1"] = ["use1-az4", "use1-az5", "use1-az6"],
        ["us-east-2"] = ["use2-az1", "use2-az2"],
        ["us-west-2"] = ["usw2-az1", "usw2-az3", "usw2-az4"],
        ["ap-south-1"] = ["aps1-az1", "aps1-az3"],
        ["ap-northeast-1"] = ["apne1-az1", "apne1-az4"],
        ["eu-central-1"] = ["euc1-az1", "euc1-az2"],
        ["eu-west-1"] = ["euw1-az1", "euw1-az3"],
        ["eu-north-1"] = ["eun1-az1", "eun1-az2", "eun1-az3"],
    };

    /// <summary>
    /// A directory bucket's name: a base name of lowercase letters, digits and hyphens (no periods), the
    /// zone id, and <c>--x-s3</c>.
    /// </summary>
    private static readonly Regex DirectoryBucketName = new(
        "^(?<base>[a-z0-9][a-z0-9-]*[a-z0-9])--(?<zone>[a-z0-9]+-az[0-9]+)--x-s3$",
        RegexOptions.CultureInvariant);

    /// <summary>The operations a <c>ReadOnly</c> session may make.</summary>
    private static readonly HashSet<string> SessionReadOperations = new(StringComparer.Ordinal)
    {
        "GetObject", "HeadObject", "HeadBucket", "ListObjectsV2", "ListObjects", "ListMultipartUploads", "ListParts",
        "GetObjectAttributes", "CreateSession",
    };

    /// <summary>
    /// Creates a directory bucket: <c>{base}--{zone id}--x-s3</c>, in a zone of the request's region that
    /// offers S3 Express One Zone (another name is <c>InvalidBucketName</c>), configured as a
    /// single-zone directory bucket in that zone.
    /// </summary>
    private CreateBucketOutput CreateDirectoryBucket(string name, CreateBucketRequest request)
    {
        var configuration = request.CreateBucketConfiguration!;

        // A name without the directory suffix goes to the general purpose endpoint, whose schema has
        // no Bucket or Location element.
        if (!name.EndsWith("--x-s3", StringComparison.Ordinal))
        {
            throw S3Errors.MalformedXml();
        }

        var match = DirectoryBucketName.Match(name);
        if (!match.Success || name.Length > 63 || !S3BucketNames.IsValid(match.Groups["base"].Value.PadRight(3, '0'))
            || !ExpressZones.TryGetValue(Region, out var zones) || !zones.Contains(match.Groups["zone"].Value))
        {
            throw S3Errors.InvalidBucketName(name);
        }

        if (configuration.Bucket!.Type is not (null or "Directory")
            || configuration.Bucket.DataRedundancy is not (null or "SingleAvailabilityZone" or "SingleLocalZone")
            || configuration.Location?.Type is not (null or "AvailabilityZone" or "LocalZone"))
        {
            throw S3Errors.MalformedXml();
        }

        // Every zone the cloud serves is an Availability Zone: no Local Zone takes a directory bucket.
        if (configuration.Bucket.DataRedundancy == "SingleLocalZone")
        {
            throw S3Errors.InvalidRequest("Invalid Data Redundancy value for Bucket configuration.");
        }

        if (configuration.Location?.Type == "LocalZone")
        {
            throw S3Errors.MalformedXml();
        }

        if (configuration.Location?.Name is { } zone && zone != match.Groups["zone"].Value)
        {
            throw S3Errors.InvalidRequest("Invalid Name value for Location configuration.");
        }

        lock (Store.Gate)
        {
            RequireOnAccount("s3express:CreateBucket", $"arn:aws:s3express:{Region}:{_cloud.CurrentAccountId}:bucket/{name}");
            if (Store.Buckets.TryGetValue(name, out var existing))
            {
                throw existing.OwnerId == OwnerId ? S3Errors.BucketAlreadyOwnedByYou(name) : S3Errors.BucketAlreadyExists(name);
            }

            var bucket = new S3Bucket(name, Region, OwnerId, NowToTheSecond);
            if (configuration.Tags is { Count: > 0 } tags)
            {
                bucket.Tags = [.. tags];
            }

            Store.Buckets.Add(name, bucket);
            return new CreateBucketOutput { Location = Region, BucketArn = bucket.DirectoryArn(_cloud.CurrentAccountId) };
        }
    }

    /// <summary>The account's directory buckets, in name order, paged by <c>MaxDirectoryBuckets</c>.</summary>
    public override ListDirectoryBucketsOutput ListDirectoryBuckets(ListDirectoryBucketsRequest request)
    {
        if (request.MaxDirectoryBuckets is < 0 or > 1000)
        {
            throw S3Errors.InvalidArgument("Argument max-directory-buckets must be an integer between 0 and 1000", "max-directory-buckets",
                request.MaxDirectoryBuckets.Value.ToString(System.Globalization.CultureInfo.InvariantCulture));
        }

        lock (Store.Gate)
        {
            RequireOnAccount("s3express:ListAllMyDirectoryBuckets", $"arn:aws:s3express:{Region}:{_cloud.CurrentAccountId}:*");
            var after = DecodeToken(request.ContinuationToken);
            var buckets = Store.Buckets.Values
                .Where(b => b.OwnerId == OwnerId && b.IsDirectory && b.Region == Region)
                .OrderBy(b => b.Name, StringComparer.Ordinal)
                .Where(b => after is null || string.CompareOrdinal(b.Name, after) > 0)
                .ToList();
            var page = buckets.Take(request.MaxDirectoryBuckets is { } max and > 0 ? max : 1000).ToList();
            return new ListDirectoryBucketsOutput
            {
                Buckets = [.. page.Select(b => new Bucket
                {
                    Name = b.Name,
                    CreationDate = b.Created,
                    BucketRegion = b.Region,
                    BucketArn = b.DirectoryArn(_cloud.CurrentAccountId),
                })],
                ContinuationToken = page.Count < buckets.Count ? EncodeToken(page[^1].Name) : null,
            };
        }
    }

    /// <summary>
    /// Mints a session for a bucket: credentials that last five minutes, scoped to the bucket and to
    /// its mode (<c>ReadWrite</c>, or <c>ReadOnly</c>, which may only read). Every call mints a new one.
    /// </summary>
    public override CreateSessionOutput CreateSession(CreateSessionRequest request)
    {
        var mode = request.SessionMode ?? "ReadWrite";
        if (mode is not ("ReadWrite" or "ReadOnly"))
        {
            throw S3Errors.InvalidArgument("Invalid session mode", "x-amz-create-session-mode", mode);
        }

        lock (Store.Gate)
        {
            if (request.Bucket is { } name && name.EndsWith("--x-s3", StringComparison.Ordinal) && !Store.Buckets.ContainsKey(name))
            {
                throw S3Errors.DirectoryNoSuchBucket(name);
            }

            var bucket = GetBucket(request.Bucket);
            var (serverSideEncryption, kmsKeyId) = SessionEncryption(bucket, request);
            var now = Now;
            foreach (var expired in bucket.Sessions.Where(s => s.Value.Expiration <= now).Select(s => s.Key).ToList())
            {
                bucket.Sessions.Remove(expired);
            }

            var session = new S3ExpressSession(
                "ASIA" + RandomCharacters(16),
                RandomToken(30),
                RandomToken(96),
                mode,
                serverSideEncryption,
                new DateTime(now.Ticks - (now.Ticks % TimeSpan.TicksPerSecond), DateTimeKind.Utc) + SessionLifetime)
            {
                SseKmsKeyId = kmsKeyId,
                Creator = CallerArn,
            };
            bucket.Sessions[session.Token] = session;
            Store.ExpressAccessKeys.Add(session.AccessKeyId);
            return new CreateSessionOutput
            {
                Credentials = new SessionCredentials
                {
                    AccessKeyId = session.AccessKeyId,
                    SecretAccessKey = session.SecretAccessKey,
                    SessionToken = session.Token,
                    Expiration = session.Expiration,
                },
                ServerSideEncryption = session.ServerSideEncryption,
                SSEKMSKeyId = session.SseKmsKeyId,
                BucketKeyEnabled = session.SseKmsKeyId is null ? null : true,
            };
        }
    }

    /// <summary>
    /// The encryption a session writes with: the bucket's default encryption, or what the request asks
    /// for. A directory bucket's SSE-KMS default fixes its key: a session may ask for SSE-S3, or for
    /// SSE-KMS with that key, S3 Bucket Keys on, and (if it names one) the bucket's ARN as the
    /// encryption context; it may not ask for SSE-KMS on a bucket whose default is SSE-S3.
    /// </summary>
    private (string ServerSideEncryption, string? KmsKeyId) SessionEncryption(S3Bucket bucket, CreateSessionRequest request)
    {
        var defaults = DefaultEncryption(bucket);
        var bucketAlgorithm = defaults?.SSEAlgorithm ?? "AES256";
        var algorithm = request.ServerSideEncryption ?? bucketAlgorithm;
        if (algorithm != "aws:kms")
        {
            return (algorithm, null);
        }

        if (bucketAlgorithm != "aws:kms")
        {
            throw S3Errors.InvalidRequest("Default Server Side Encryption of Bucket does not specify KMS but request header specifies KMS.");
        }

        if (request.SSEKMSKeyId is { } keyId && keyId != defaults!.KMSMasterKeyID)
        {
            throw S3Errors.InvalidRequest(DirectoryKmsKeyChange);
        }

        if (request.BucketKeyEnabled == false)
        {
            throw S3Errors.InvalidRequest("S3 Bucket Keys must be set to true for server-side encryption with AWS KMS (SSE-KMS).");
        }

        if (request.SSEKMSEncryptionContext is { } context && !NamesOnly(context, bucket.DirectoryArn(_cloud.CurrentAccountId)))
        {
            throw S3Errors.InvalidRequest("The SSE-KMS for this bucket only accepts bucket_ARN as the encryption context value.");
        }

        return (algorithm, defaults!.KMSMasterKeyID);
    }

    /// <summary>Whether a base64 JSON encryption context's every value is the bucket's ARN.</summary>
    private static bool NamesOnly(string context, string arn)
    {
        try
        {
            using var document = System.Text.Json.JsonDocument.Parse(Convert.FromBase64String(context));
            return document.RootElement.ValueKind == System.Text.Json.JsonValueKind.Object
                && document.RootElement.EnumerateObject().All(p => p.Value.ValueKind == System.Text.Json.JsonValueKind.String && p.Value.GetString() == arn);
        }
        catch (Exception ex) when (ex is FormatException or System.Text.Json.JsonException)
        {
            return false;
        }
    }

    /// <summary>
    /// What a write to a directory bucket (PutObject, CreateMultipartUpload) may not ask for: a
    /// customer-provided key (<c>NotImplemented</c>), other server-side encryption than its session's
    /// (see <see cref="CheckSessionEncryption"/>), or an SSE-KMS encryption context naming anything but
    /// the bucket's ARN (<c>InvalidRequest</c>).
    /// </summary>
    private void CheckDirectoryWrite(S3Bucket bucket, string? serverSideEncryption, string? customerKey, string? encryptionContext)
    {
        if (!bucket.IsDirectory)
        {
            return;
        }

        if (customerKey is not null)
        {
            throw new S3Exception("NotImplemented", "This bucket does not support server side encryption with a customer provided key.", HttpStatusCode.NotImplemented);
        }

        CheckSessionEncryption(bucket, serverSideEncryption);
        if (encryptionContext is not null && !NamesOnly(encryptionContext, bucket.DirectoryArn(_cloud.CurrentAccountId)))
        {
            throw S3Errors.InvalidRequest("The SSE-KMS for this bucket only accepts bucket_ARN as the encryption context value.");
        }
    }

    /// <summary>What a directory bucket answers a listing under a prefix that doesn't end in <c>/</c>.</summary>
    private const string DirectoryUnterminatedPrefix =
        "This bucket does not support a prefix that does not end in a delimiter. Specify a prefix path ending with a delimiter and try again.";

    /// <summary>What a directory bucket answers a request to use another KMS key than its default's.</summary>
    private const string DirectoryKmsKeyChange =
        "After an AWS KMS key has been specified for default encryption on a directory bucket, you can\u2019t change the bucket\u2019s default encryption to use a different KMS key";

    /// <summary>
    /// The encryption a write that names none gets: in a directory bucket, the session's that signs the
    /// request (its encryption is fixed when it is created); otherwise the bucket's default.
    /// </summary>
    private (string? Algorithm, string? KmsKeyId, bool? BucketKeyEnabled) HeaderlessEncryption(S3Bucket bucket)
    {
        if (bucket.IsDirectory && RequestSession(bucket) is { } session)
        {
            return (session.ServerSideEncryption, session.SseKmsKeyId, session.SseKmsKeyId is null ? null : true);
        }

        return (DefaultEncryption(bucket)?.SSEAlgorithm, DefaultEncryption(bucket)?.KMSMasterKeyID, DefaultBucketKey(bucket));
    }

    /// <summary>
    /// A directory bucket keeps the first KMS key its default encryption names: a later default naming
    /// another key is <c>InvalidRequest</c>.
    /// </summary>
    private static void CheckDirectoryDefaultKey(S3Bucket bucket, IEnumerable<ServerSideEncryptionRule> rules)
    {
        if (!bucket.IsDirectory || DefaultEncryption(bucket) is not { SSEAlgorithm: "aws:kms", KMSMasterKeyID: { } current })
        {
            return;
        }

        if (rules.Any(r => r.ApplyServerSideEncryptionByDefault is { SSEAlgorithm: "aws:kms", KMSMasterKeyID: { } key } && key != current))
        {
            throw S3Errors.InvalidRequest(DirectoryKmsKeyChange);
        }
    }

    /// <summary>
    /// A request to a directory bucket for something it doesn't support is refused (see
    /// <see cref="CheckDirectoryOperation"/>). One signed with a session (<c>x-amz-s3session-token</c>) is refused
    /// (<c>AccessDenied</c>) when the session is unknown to the bucket (minted for another one), has
    /// expired, or is <c>ReadOnly</c> and the request writes. Requests without a session token (the
    /// control endpoint's, CreateSession's) are not checked.
    /// </summary>
    partial void AuthorizeSession(S3Bucket bucket)
    {
        if (!bucket.IsDirectory)
        {
            return;
        }

        CheckDirectoryOperation(Request?.Operation);
        if (Request?.ExpressSessionToken is not { } token || Request.Operation == "CreateSession")
        {
            return;
        }

        if (!bucket.Sessions.TryGetValue(token, out var session) || session.Expiration <= Now
            || (session.Mode == "ReadOnly" && !SessionReadOperations.Contains(Request.Operation ?? string.Empty)))
        {
            throw S3Errors.AccessDenied();
        }
    }

    /// <summary>
    /// Refuses what a directory bucket doesn't support: object tags (<c>NotImplemented</c>), the
    /// versioning, notification, replication and Transfer Acceleration configurations, whose documents
    /// S3 reads as a malformed <c>CreateBucketConfiguration</c> (<c>InvalidArgument</c>), and reading
    /// Transfer Acceleration, versioning or notifications (<c>MethodNotAllowed</c>), and a bucket ACL
    /// (<c>NotImplemented</c>).
    /// </summary>
    private static void CheckDirectoryOperation(string? operation)
    {
        switch (operation)
        {
            case "PutObjectTagging" or "GetObjectTagging" or "DeleteObjectTagging":
                throw new S3Exception("NotImplemented", "This bucket does not support Object Tags.", HttpStatusCode.NotImplemented);
            case "PutBucketVersioning":
                throw S3Errors.InvalidArgument("VersioningConfiguration is not valid, expected CreateBucketConfiguration");
            case "PutBucketNotificationConfiguration":
                throw S3Errors.InvalidArgument("NotificationConfiguration is not valid, expected CreateBucketConfiguration");
            case "PutBucketReplication":
                throw S3Errors.InvalidArgument("ReplicationConfiguration is not valid, expected CreateBucketConfiguration");
            case "PutBucketAccelerateConfiguration":
                throw S3Errors.InvalidArgument("AccelerateConfiguration is not valid, expected CreateBucketConfiguration");
            case "PutBucketAcl" or "PutBucketLogging" or "PutBucketWebsite" or "PutBucketRequestPayment" or "PutBucketDefaultStorageClass":
                throw S3Errors.FunctionalityNotImplemented();
            case "GetBucketAccelerateConfiguration" or "GetBucketVersioning" or "GetBucketNotificationConfiguration"
                or "GetBucketLogging" or "GetBucketWebsite" or "GetBucketRequestPayment" or "GetBucketDefaultStorageClass":
                throw S3Errors.MethodNotAllowed("GET", "BUCKET");
            case "GetObjectLockConfiguration" or "PutObjectLockConfiguration":
                throw DirectoryObjectLocks();
            case "PutObjectAnnotation" or "GetObjectAnnotation" or "ListObjectAnnotations" or "DeleteObjectAnnotation":
                throw new S3Exception("NotImplemented", "This bucket does not support Object Annotation.", HttpStatusCode.NotImplemented);
            case "PutObjectAcl":
                throw new S3Exception("NotSupported", "This bucket does not support ACLs", HttpStatusCode.NotImplemented);
        }
    }

    /// <summary>What a directory bucket answers a request for Object Lock: its configuration, or a write's lock headers.</summary>
    private static S3Exception DirectoryObjectLocks() =>
        new("NotImplemented", "This bucket does not support Object Locks.", HttpStatusCode.NotImplemented);

    /// <summary>
    /// S3 names a directory bucket's region (<c>x-amz-bucket-region</c>) on every refusal of a request to
    /// it; without it, SDKs treat the refusal as a wrong-region answer and go looking for the bucket.
    /// </summary>
    internal static void AddDirectoryBucketRegion(Http.S3WireRequest request, InMemoryAwsCloud cloud, Http.S3WireResponse response)
    {
        if (request.Bucket is not { } name || !name.EndsWith("--x-s3", StringComparison.Ordinal) || response.Header("x-amz-bucket-region") is not null)
        {
            return;
        }

        lock (cloud.S3.Gate)
        {
            if (cloud.S3.Buckets.TryGetValue(name, out var bucket))
            {
                response.SetHeader("x-amz-bucket-region", bucket.Region);
            }
            else if (request.Operation == "CreateBucket" && request.Region is { } region)
            {
                // A refused create names the region it was asked in, where the bucket would have been.
                response.SetHeader("x-amz-bucket-region", region);
            }
        }
    }

    /// <summary>The session the request is signed with, if it names one of the bucket's.</summary>
    private S3ExpressSession? RequestSession(S3Bucket bucket) =>
        Request?.ExpressSessionToken is { } token && bucket.Sessions.TryGetValue(token, out var session) ? session : null;

    /// <summary>
    /// PutObject with <c>WriteOffsetBytes</c>: appends the body to an object in a directory bucket. The
    /// offset must be the object's current size (<c>InvalidWriteOffset</c> otherwise), and the append
    /// carries at least a byte and no user metadata. An object that doesn't exist yet is created by a
    /// write at offset 0, which may be empty and carry metadata; at any other offset it is
    /// <c>NoSuchKey</c>. The answer's <c>Size</c> is the object's size after the append.
    /// </summary>
    private PutObjectOutput AppendObject(PutObjectRequest request)
    {
        var body = request.Body?.ToArray() ?? [];
        VerifyContentMd5(request.ContentMD5, body);
        VerifyChecksums(request, request.ChecksumAlgorithm, body);
        lock (Store.Gate)
        {
            var bucket = GetBucket(request.Bucket);
            if (!bucket.IsDirectory)
            {
                throw S3Errors.NotImplemented("PutObject");
            }

            var key = CheckKey(request.Key);
            CheckSessionEncryption(bucket, request.ServerSideEncryption);
            var current = bucket.Current(key);
            if (current is null && request.WriteOffsetBytes != 0)
            {
                throw S3Errors.NoSuchKey(key);
            }

            var size = current?.Size ?? 0;
            if (request.WriteOffsetBytes != size)
            {
                throw new S3Exception("InvalidWriteOffset", "The write offset value that you specified does not match the current object size.", HttpStatusCode.BadRequest);
            }

            if (current is not null && body.Length == 0)
            {
                throw S3Errors.InvalidArgument("Request body cannot be empty when 'write offset' is specified");
            }

            if (current is not null && request.Metadata is { Count: > 0 })
            {
                throw S3Errors.InvalidArgument("Cannot specify both a write offset value and user-defined object metadata for existing objects.");
            }

            var data = new byte[size + body.LongLength];
            if (current is not null)
            {
                Buffer.BlockCopy(current.Data, 0, data, 0, current.Data.Length);
            }

            Buffer.BlockCopy(body, 0, data, (int)size, body.Length);

            // An append is encrypted as the object already is: one whose session (or headers) would
            // encrypt it otherwise is refused.
            var headerless = HeaderlessEncryption(bucket);
            var sse = request.ServerSideEncryption ?? headerless.Algorithm ?? "AES256";
            if (current is not null && current.ServerSideEncryption != sse)
            {
                throw new S3Exception(
                    "EncryptionTypeMismatch",
                    "The existing object was created with a different encryption type. Subsequent write requests must include the appropriate encryption parameters in the request or while creating the session.",
                    HttpStatusCode.BadRequest);
            }

            var version = new S3ObjectVersion
            {
                Key = key,
                VersionId = S3ObjectVersion.NullVersionId,
                Data = data,
                ETag = DirectoryMultipartETag(data),
                LastModified = NowToTheSecond,
                ContentType = current?.ContentType ?? request.ContentType ?? "binary/octet-stream",
                ContentEncoding = current?.ContentEncoding ?? request.ContentEncoding,
                ContentDisposition = current?.ContentDisposition ?? request.ContentDisposition,
                ContentLanguage = current?.ContentLanguage ?? request.ContentLanguage,
                CacheControl = current?.CacheControl ?? request.CacheControl,
                Expires = current?.Expires ?? request.Expires,
                Metadata = current?.Metadata ?? request.Metadata ?? new Dictionary<string, string>(StringComparer.Ordinal),
                StorageClass = "EXPRESS_ONEZONE",
                ServerSideEncryption = current?.ServerSideEncryption ?? sse,
                SseKmsKeyId = current is null ? SseKmsKeyArn(bucket, sse, request.SSEKMSKeyId ?? (request.ServerSideEncryption is null ? headerless.KmsKeyId : null)) : current.SseKmsKeyId,
                BucketKeyEnabled = current is null ? (request.ServerSideEncryption is null ? headerless.BucketKeyEnabled : request.BucketKeyEnabled) : current.BucketKeyEnabled,
                ChecksumAlgorithm = "CRC64NVME",
                Checksum = S3Checksums.Compute("CRC64NVME", data),
                ChecksumType = "FULL_OBJECT",
                Tags = current?.Tags ?? [],
                OwnerId = OwnerId,
            };
            bucket.Add(version);
            OnObjectWritten(bucket, version, "ObjectCreated:Put");
            var output = new PutObjectOutput
            {
                ETag = version.ETag,
                ServerSideEncryption = version.ServerSideEncryption,
                SSEKMSKeyId = version.SseKmsKeyId,
                ChecksumType = version.ChecksumType,
                Size = version.Size,
            };
            SetChecksum(output, version.ChecksumAlgorithm, version.Checksum);
            return output;
        }
    }

    /// <summary>
    /// A write to a directory bucket is encrypted as its session was created: a request header asking
    /// for another server-side encryption is <c>InvalidRequest</c>.
    /// </summary>
    private void CheckSessionEncryption(S3Bucket bucket, string? serverSideEncryption)
    {
        if (serverSideEncryption is null || RequestSession(bucket) is not { } session || session.ServerSideEncryption == serverSideEncryption)
        {
            return;
        }

        throw S3Errors.InvalidRequest(
            $"Session was created with ServerSideEncryption as {EncryptionName(session.ServerSideEncryption)} but request header specifies {EncryptionName(serverSideEncryption)}.");

        static string EncryptionName(string algorithm) => algorithm switch
        {
            "aws:kms" => "SSE-KMS",
            "aws:kms:dsse" => "DSSE-KMS",
            _ => algorithm,
        };
    }

    /// <summary>
    /// The ETag of an object a directory bucket assembles (a completed multipart upload, an append):
    /// an opaque digest of the whole object, not the MD5 of the parts' MD5s.
    /// </summary>
    private static string DirectoryMultipartETag(byte[] data) =>
        "\"" + S3Checksums.Hex(SHA256.HashData(data).Take(16).ToArray()) + "\"";

    /// <summary>
    /// A directory bucket lists only with <c>/</c> as the delimiter, only under a prefix that ends in
    /// it, and never after a <c>start-after</c> key.
    /// </summary>
    partial void CheckDirectoryListing(S3Bucket bucket, ListObjectsV2Request request)
    {
        if (!bucket.IsDirectory)
        {
            return;
        }

        if (request.StartAfter is not null)
        {
            throw new S3Exception("NotSupported", "This bucket does not support start-after query parameter for ListObjectsV2 API.", HttpStatusCode.NotImplemented);
        }

        if (request.Delimiter is not null && request.Delimiter != "/")
        {
            throw S3Errors.InvalidRequest("This bucket only supports '/' as a delimiter");
        }

        if (!string.IsNullOrEmpty(request.Prefix) && request.Prefix![request.Prefix.Length - 1] != '/')
        {
            throw S3Errors.InvalidRequest(DirectoryUnterminatedPrefix);
        }
    }

    /// <summary>
    /// A directory bucket lists the directory of a multipart upload in progress as a common prefix,
    /// as soon as the upload starts and until it is completed or aborted.
    /// </summary>
    partial void ListInflightUploads(S3Bucket bucket, ListObjectsV2Request request, ListObjectsV2Output output)
    {
        if (!bucket.IsDirectory || request.Delimiter != "/" || bucket.Uploads.Count == 0)
        {
            return;
        }

        var prefix = request.Prefix ?? string.Empty;
        var prefixes = new SortedSet<string>((output.CommonPrefixes ?? []).Select(p => p.Prefix ?? string.Empty), S3KeyComparer.Instance);
        var added = false;
        foreach (var upload in bucket.Uploads.Values)
        {
            if (!upload.Key.StartsWith(prefix, StringComparison.Ordinal))
            {
                continue;
            }

            var slash = upload.Key.IndexOf('/', prefix.Length);
            if (slash >= 0 && prefixes.Add(upload.Key.Substring(0, slash + 1)))
            {
                added = true;
            }
        }

        if (added)
        {
            output.CommonPrefixes = [.. prefixes.Select(p => new CommonPrefix { Prefix = p })];
            output.KeyCount = (output.Contents?.Count ?? 0) + output.CommonPrefixes.Count;
        }
    }

    /// <summary>
    /// A copy into a directory bucket can't carry object tags over from its source, nor be encrypted
    /// with a customer key (<c>NotImplemented</c>).
    /// </summary>
    private static void CheckDirectoryCopy(S3Bucket bucket, S3ObjectVersion source, CopyObjectRequest request)
    {
        if (!bucket.IsDirectory)
        {
            return;
        }

        if (request.TaggingDirective != "REPLACE" && source.Tags.Count > 0)
        {
            throw new S3Exception("NotImplemented", "This bucket does not support copying source objects with Object Tags.", HttpStatusCode.NotImplemented);
        }

        if (request.SSECustomerAlgorithm is not null || request.SSECustomerKey is not null)
        {
            throw new S3Exception("NotImplemented", "This bucket does not support server side encryption with a customer provided key.", HttpStatusCode.NotImplemented);
        }
    }

    private static string RandomCharacters(int count)
    {
        const string alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZ234567";
        var bytes = new byte[count];
        Random.GetBytes(bytes);
        var chars = new char[count];
        for (var i = 0; i < count; i++)
        {
            chars[i] = alphabet[bytes[i] % alphabet.Length];
        }

        return new string(chars);
    }
}

/// <summary>An S3 Express session CreateSession minted for a directory bucket.</summary>
internal sealed record S3ExpressSession(
    string AccessKeyId,
    string SecretAccessKey,
    string Token,
    string Mode,
    string ServerSideEncryption,
    DateTime Expiration)
{
    /// <summary>The KMS key an SSE-KMS session writes with; null for SSE-S3.</summary>
    public string? SseKmsKeyId { get; init; }

    /// <summary>The ARN of the caller who created it.</summary>
    public required string Creator { get; init; }
}

/// <summary>What the store keeps for S3 Express One Zone.</summary>
internal sealed partial class S3Store
{
    /// <summary>
    /// The access keys of every session CreateSession minted, those of deleted buckets too: a request signed with
    /// one that names its session is refused for that or its bucket, not for a key nobody knows.
    /// </summary>
    public HashSet<string> ExpressAccessKeys { get; } = new(StringComparer.Ordinal);
}

/// <summary>What a bucket keeps for S3 Express One Zone.</summary>
internal sealed partial class S3Bucket
{
    /// <summary>Whether this is a directory bucket (S3 Express One Zone): its name ends <c>--x-s3</c>, which no general purpose bucket's may.</summary>
    public bool IsDirectory => Name.EndsWith("--x-s3", StringComparison.Ordinal);

    /// <summary>The sessions CreateSession minted for this bucket, by session token.</summary>
    public Dictionary<string, S3ExpressSession> Sessions { get; } = new(StringComparer.Ordinal);

    /// <summary>A directory bucket's ARN: <c>arn:aws:s3express:region:account:bucket/name</c>.</summary>
    public string DirectoryArn(string accountId) => $"arn:aws:s3express:{Region}:{accountId}:bucket/{Name}";

    /// <summary>The Availability Zone id a directory bucket's name carries (<c>{base}--{zone id}--x-s3</c>).</summary>
    public string? DirectoryZoneId
    {
        get
        {
            if (!IsDirectory)
            {
                return null;
            }

            var end = Name.Length - "--x-s3".Length;
            var start = Name.LastIndexOf("--", end - 1, StringComparison.Ordinal);
            return start < 0 ? null : Name.Substring(start + 2, end - start - 2);
        }
    }
}
