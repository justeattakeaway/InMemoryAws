using System.Globalization;
using System.Net;
using InMemoryAws.S3.Model;

namespace InMemoryAws.S3;

internal sealed partial class InternalS3Client
{
    /// <summary>
    /// Writes an object: checks <c>Content-MD5</c> and any <c>x-amz-checksum-*</c> against the body,
    /// applies <c>If-None-Match: *</c> and <c>If-Match</c>, and stores a new version (replacing the
    /// <c>null</c> version unless versioning is enabled). With no checksum sent, S3 computes CRC64NVME.
    /// </summary>
    public override PutObjectOutput PutObject(PutObjectRequest request)
    {
        if (request.WriteOffsetBytes is not null)
        {
            return AppendObject(request);
        }

        var data = request.Body?.ToArray() ?? [];
        VerifyContentMd5(request.ContentMD5, data);
        var (algorithm, checksum) = VerifyChecksums(request, request.ChecksumAlgorithm, data);
        algorithm ??= "CRC64NVME";
        checksum ??= S3Checksums.Compute(algorithm, data);
        var tags = ParseTagHeader(request.Tagging);
        var metadata = request.Metadata ?? new Dictionary<string, string>(StringComparer.Ordinal);
        CheckMetadataSize(metadata);
        var storageClass = CheckStorageClass(request.StorageClass);
        CheckKmsKeyIdHeader(request.ServerSideEncryption, request.SSEKMSKeyId);
        var sseCustomerKeyMd5 = SseCustomerKeyMd5(request.SSECustomerAlgorithm, request.SSECustomerKey, request.SSECustomerKeyMD5);
        if (sseCustomerKeyMd5 is not null && request.ServerSideEncryption is not null)
        {
            throw S3Errors.InvalidArgument(
                "Server Side Encryption with Customer provided key is incompatible with the encryption method specified",
                "x-amz-server-side-encryption",
                request.ServerSideEncryption);
        }

        lock (Store.Gate)
        {
            var bucket = GetBucket(request.Bucket);
            var key = CheckKey(request.Key);
            CheckDirectoryWrite(bucket, request.ServerSideEncryption, request.SSECustomerAlgorithm ?? request.SSECustomerKey, request.SSEKMSEncryptionContext);
            CheckWriteConditions(bucket, key, request.IfMatch, request.IfNoneMatch);
            var headerless = HeaderlessEncryption(bucket);
            var sse = request.ServerSideEncryption ?? headerless.Algorithm ?? "AES256";
            var version = new S3ObjectVersion
            {
                Key = key,
                VersionId = NextVersionId(bucket),
                Data = data,
                ETag = SinglePartETag(data, sse),
                LastModified = NowToTheSecond,
                ContentType = request.ContentType ?? "binary/octet-stream",
                ContentEncoding = request.ContentEncoding,
                ContentDisposition = request.ContentDisposition,
                ContentLanguage = request.ContentLanguage,
                CacheControl = request.CacheControl,
                Expires = request.Expires,
                WebsiteRedirectLocation = request.WebsiteRedirectLocation,
                Metadata = metadata,
                StorageClass = WriteStorageClass(bucket, request.StorageClass, storageClass),
                ServerSideEncryption = sse,
                SseKmsKeyId = SseKmsKeyArn(bucket, sse, request.SSEKMSKeyId ?? (request.ServerSideEncryption is null ? headerless.KmsKeyId : null)),
                BucketKeyEnabled = ReportedBucketKey(request.BucketKeyEnabled ?? (request.ServerSideEncryption is null ? headerless.BucketKeyEnabled : NamedKmsBucketKey(bucket, request.ServerSideEncryption))),
                SseCustomerKeyMd5 = sseCustomerKeyMd5,
                ChecksumAlgorithm = algorithm,
                Checksum = checksum,
                ChecksumType = "FULL_OBJECT",
                Tags = tags,
                OwnerId = OwnerId,
                Acl = WriteAcl(bucket),
            };
            ApplyObjectLock(bucket, version, request);
            bucket.Add(version);
            OnObjectWritten(bucket, version, "ObjectCreated:Put");
            ReplicateWrite(bucket, version);
            var output = new PutObjectOutput
            {
                ETag = version.ETag,

                // A write to a bucket whose versioning is suspended answers no version id, though the
                // version it wrote is the null one.
                VersionId = version.VersionId == S3ObjectVersion.NullVersionId ? null : VersionIdHeader(bucket, version),
                ServerSideEncryption = version.SseCustomerKeyMd5 is null ? version.ServerSideEncryption : null,
                SSEKMSKeyId = version.SseKmsKeyId,
                BucketKeyEnabled = version.BucketKeyEnabled,
                SSECustomerAlgorithm = version.SseCustomerKeyMd5 is null ? null : "AES256",
                SSECustomerKeyMD5 = version.SseCustomerKeyMd5,
                ChecksumType = version.ChecksumType,
                Expiration = LifecycleExpiration(bucket, version),
            };
            SetChecksum(output, version.ChecksumAlgorithm, version.Checksum);
            return output;
        }
    }

    /// <summary>
    /// An object, or the part or range of it the request asks for. A key whose current version is a
    /// delete marker is <c>NoSuchKey</c> (with <c>x-amz-delete-marker</c>); a delete marker asked for
    /// by version id is <c>MethodNotAllowed</c>.
    /// </summary>
    public override GetObjectOutput GetObject(GetObjectRequest request)
    {
        CheckChecksumMode(request.ChecksumMode);
        lock (Store.Gate)
        {
            var bucket = GetBucket(request.Bucket);
            var version = ReadableVersion(bucket, request);
            CheckArchivedRead(version);
            var output = new GetObjectOutput();
            var (offset, length) = Describe(bucket, version, request, output);
            output.Body = new ReadOnlyMemory<byte>(version.Data, (int)offset, (int)length);
            return output;
        }
    }

    public override HeadObjectOutput HeadObject(HeadObjectRequest request)
    {
        CheckChecksumMode(request.ChecksumMode);
        lock (Store.Gate)
        {
            var bucket = GetBucket(request.Bucket);
            var version = ReadableVersion(bucket, request);
            var output = new HeadObjectOutput();
            Describe(bucket, version, request, output);
            return output;
        }
    }

    /// <summary><c>x-amz-checksum-mode</c> takes only <c>ENABLED</c>, in that case.</summary>
    private static void CheckChecksumMode(string? mode)
    {
        if (mode is not (null or "ENABLED"))
        {
            throw S3Errors.InvalidRequest("Value for x-amz-checksum-mode header is invalid.");
        }
    }

    /// <summary>
    /// Deletes an object. Without a version id: in a bucket that was never versioned the object goes;
    /// with versioning enabled a delete marker becomes its current version; with versioning suspended
    /// a delete marker replaces its <c>null</c> version. With a version id, that version goes for good.
    /// Deleting what isn't there succeeds.
    /// </summary>
    public override DeleteObjectOutput DeleteObject(DeleteObjectRequest request)
    {
        lock (Store.Gate)
        {
            var bucket = GetBucket(request.Bucket);
            var key = CheckKey(request.Key);
            CheckDeleteIfMatch(bucket, key, request);
            var result = DeleteOne(bucket, key, request.VersionId, request.BypassGovernanceRetention == true);
            return new DeleteObjectOutput
            {
                DeleteMarker = result.DeleteMarker ? true : null,
                VersionId = result.VersionId,
            };
        }
    }

    /// <summary>What deleting one key or version did.</summary>
    private readonly record struct DeleteResult(bool DeleteMarker, string? VersionId);

    /// <summary>Deletes a key (or one version of it) as DeleteObject does; shared with DeleteObjects.</summary>
    private DeleteResult DeleteOne(S3Bucket bucket, string key, string? versionId, bool bypassGovernance)
    {
        if (versionId is not null)
        {
            CheckVersionIdFormat(versionId);
            var existing = bucket.Version(key, versionId);
            if (existing is null)
            {
                return new DeleteResult(false, versionId);
            }

            CheckDeletable(bucket, existing, bypassGovernance);
            bucket.Remove(key, versionId);
            OnObjectRemoved(bucket, existing, "ObjectRemoved:Delete");
            return new DeleteResult(existing.IsDeleteMarker, versionId);
        }

        foreach (var upload in bucket.Uploads.Values)
        {
            // Even when the key holds nothing to delete.
            upload.KeyDeleted |= upload.Key == key;
        }

        if (bucket.Versioning is null)
        {
            var current = bucket.Current(key);
            if (current is not null)
            {
                bucket.Remove(key, current.VersionId);
                OnObjectRemoved(bucket, current, "ObjectRemoved:Delete");
            }

            return new DeleteResult(false, null);
        }

        var marker = new S3ObjectVersion
        {
            Key = key,
            VersionId = NextVersionId(bucket),
            IsDeleteMarker = true,
            LastModified = NowToTheSecond,
            OwnerId = OwnerId,
        };
        bucket.Add(marker);
        OnObjectRemoved(bucket, marker, "ObjectRemoved:DeleteMarkerCreated");
        ReplicateDeleteMarker(bucket, marker);
        return new DeleteResult(true, marker.VersionId);
    }

    /// <summary>Refuses to delete a version Object Lock protects; answers nothing for a bucket without Object Lock.</summary>
    partial void CheckDeletableCore(S3Bucket bucket, S3ObjectVersion version, bool bypassGovernance);

    private void CheckDeletable(S3Bucket bucket, S3ObjectVersion version, bool bypassGovernance) =>
        CheckDeletableCore(bucket, version, bypassGovernance);

    /// <summary>
    /// Deletes up to 1000 keys or versions, answering each in <c>Deleted</c> (unless <c>Quiet</c>) or
    /// <c>Errors</c>. An entry repeated in the request counts towards the 1000, but is applied and
    /// answered once.
    /// </summary>
    public override DeleteObjectsOutput DeleteObjects(DeleteObjectsRequest request)
    {
        RequireContentDigest("Missing required header for this request: Content-MD5 OR x-amz-checksum-*");
        var objects = request.Delete?.Objects;
        if (objects is null || objects.Count == 0 || objects.Count > 1000)
        {
            throw S3Errors.MalformedXml();
        }

        lock (Store.Gate)
        {
            var bucket = GetBucket(request.Bucket);
            var output = new DeleteObjectsOutput();
            var applied = new HashSet<(string?, string?, string?, DateTime?, long?)>();
            foreach (var item in objects)
            {
                if (!applied.Add((item.Key, item.VersionId, item.ETag, item.LastModifiedTime, item.Size)))
                {
                    continue;
                }

                try
                {
                    var key = item.Key ?? throw S3Errors.MalformedXml();

                    // Each entry is authorized as its own DeleteObject (or DeleteObjectVersion) on the
                    // object, so a policy denying some keys refuses just those entries.
                    if (Request is not null)
                    {
                        DenyExplicitly(bucket, item.VersionId is null ? "DeleteObject" : "DeleteObjectVersion", $"{bucket.Arn}/{key}", item);
                    }

                    CheckDeleteConditions(bucket, key, item);

                    // A version id S3 could never have minted is NoSuchVersion for its key here, where
                    // GetObject and DeleteObject refuse it as InvalidArgument.
                    if (item.VersionId is { } versionId && versionId != S3ObjectVersion.NullVersionId && !S3VersionIds.CouldBeMinted(versionId))
                    {
                        throw S3Errors.NoSuchVersion(key, versionId);
                    }

                    var result = DeleteOne(bucket, key, item.VersionId, request.BypassGovernanceRetention == true);
                    if (request.Delete!.Quiet != true)
                    {
                        (output.Deleted ??= []).Add(new DeletedObject
                        {
                            Key = key,
                            VersionId = item.VersionId,
                            DeleteMarker = result.DeleteMarker ? true : null,
                            DeleteMarkerVersionId = result.DeleteMarker ? result.VersionId : null,
                        });
                    }
                }
                catch (S3Exception ex) when (ex.ErrorCode != "MalformedXML")
                {
                    // A directory bucket names an entry's failed condition by its HTTP status line.
                    var code = bucket.IsDirectory && ex.ErrorCode == "PreconditionFailed" ? "412 Precondition Failed" : ex.ErrorCode;
                    (output.Errors ??= []).Add(new S3Error { Key = item.Key, VersionId = item.VersionId, Code = code, Message = ex.Message });
                }
            }

            return output;
        }
    }

    /// <summary>
    /// Copies an object (or one version of it) to a key. Metadata and tags are copied unless the
    /// directives say <c>REPLACE</c>; copying an object onto itself must change something.
    /// </summary>
    public override CopyObjectOutput CopyObject(CopyObjectRequest request)
    {
        var (sourceBucketName, sourceKey, sourceVersionId) = ParseCopySource(request.CopySource);
        if (request.MetadataDirective is not (null or "COPY" or "REPLACE"))
        {
            throw S3Errors.InvalidArgument("Unknown metadata directive.", "x-amz-metadata-directive", request.MetadataDirective);
        }

        if (request.TaggingDirective is not (null or "COPY" or "REPLACE"))
        {
            throw S3Errors.InvalidArgument("Unknown tagging directive.", "x-amz-tagging-directive", request.TaggingDirective);
        }

        var replaceMetadata = request.MetadataDirective == "REPLACE";
        var replaceTags = request.TaggingDirective == "REPLACE";
        var newAlgorithm = request.ChecksumAlgorithm is null ? null : S3Checksums.Normalize(request.ChecksumAlgorithm)
            ?? throw S3Errors.InvalidRequest("Checksum algorithm provided is unsupported. Please try again with any of the valid types: [CRC32, CRC32C, CRC64NVME, MD5, SHA1, SHA256, SHA512, XXHASH128, XXHASH3, XXHASH64]");
        var storageClass = request.StorageClass is null ? null : CheckStorageClass(request.StorageClass);
        CheckServerSideEncryptionHeader(request.ServerSideEncryption);
        var sseCustomerKeyMd5 = SseCustomerKeyMd5(request.SSECustomerAlgorithm, request.SSECustomerKey, request.SSECustomerKeyMD5);
        if (sseCustomerKeyMd5 is not null && request.ServerSideEncryption is not null)
        {
            throw S3Errors.InvalidArgument(
                "Server Side Encryption with Customer provided key is incompatible with the encryption method specified",
                "x-amz-server-side-encryption",
                request.ServerSideEncryption);
        }

        lock (Store.Gate)
        {
            var sourceBucket = GetSourceBucket(sourceBucketName);
            var source = SourceVersion(sourceBucket, sourceKey, sourceVersionId);
            CheckCopySourceConditions(source, request.CopySourceIfMatch, request.CopySourceIfNoneMatch, request.CopySourceIfModifiedSince, request.CopySourceIfUnmodifiedSince);
            CheckArchivedCopySource(source);
            var bucket = GetBucket(request.Bucket);
            var key = CheckKey(request.Key);
            // A bucket given a default storage class takes a self-copy with no class header: it
            // (re)applies the default, even one the object already has.
            if (bucket == sourceBucket && key == sourceKey && sourceVersionId is null && !replaceMetadata && storageClass is null
                && !bucket.DefaultStorageClassSet && request.WebsiteRedirectLocation is null && request.ServerSideEncryption is null && request.SSEKMSKeyId is null && newAlgorithm is null)
            {
                throw S3Errors.InvalidRequest("This copy request is illegal because it is trying to copy an object to itself without changing the object's metadata, storage class, website redirect location or encryption attributes.");
            }

            CheckWriteConditions(bucket, key, request.IfMatch, request.IfNoneMatch);
            var metadata = replaceMetadata ? request.Metadata ?? new Dictionary<string, string>(StringComparer.Ordinal) : new Dictionary<string, string>(source.Metadata, StringComparer.Ordinal);
            CheckMetadataSize(metadata);
            var algorithm = newAlgorithm ?? (source.ChecksumType == "COMPOSITE" ? source.ChecksumAlgorithm ?? "CRC64NVME" : source.ChecksumAlgorithm) ?? "CRC64NVME";
            var sse = request.ServerSideEncryption ?? DefaultEncryption(bucket)?.SSEAlgorithm ?? "AES256";
            var version = new S3ObjectVersion
            {
                Key = key,
                VersionId = NextVersionId(bucket),
                Data = source.Data,
                ETag = SinglePartETag(source.Data, sse),
                LastModified = NowToTheSecond,
                ContentType = replaceMetadata ? request.ContentType ?? "binary/octet-stream" : source.ContentType,
                ContentEncoding = replaceMetadata ? request.ContentEncoding : source.ContentEncoding,
                ContentDisposition = replaceMetadata ? request.ContentDisposition : source.ContentDisposition,
                ContentLanguage = replaceMetadata ? request.ContentLanguage : source.ContentLanguage,
                CacheControl = replaceMetadata ? request.CacheControl : source.CacheControl,
                Expires = replaceMetadata ? request.Expires : source.Expires,
                // A copy carries a website redirect only when the request states one, whatever the metadata directive.
                WebsiteRedirectLocation = request.WebsiteRedirectLocation,
                Metadata = metadata,
                StorageClass = storageClass ?? bucket.DefaultStorageClass ?? "STANDARD",
                ServerSideEncryption = sse,
                SseKmsKeyId = SseKmsKeyArn(bucket, sse, request.SSEKMSKeyId ?? (request.ServerSideEncryption is null ? DefaultEncryption(bucket)?.KMSMasterKeyID : null)),
                BucketKeyEnabled = ReportedBucketKey(request.BucketKeyEnabled ?? (request.ServerSideEncryption is null ? DefaultBucketKey(bucket) : NamedKmsBucketKey(bucket, request.ServerSideEncryption))),
                SseCustomerKeyMd5 = sseCustomerKeyMd5,
                ChecksumAlgorithm = algorithm,
                Checksum = S3Checksums.Compute(algorithm, source.Data),
                ChecksumType = "FULL_OBJECT",
                Tags = replaceTags ? ParseTagHeader(request.Tagging) : [.. source.Tags.Select(t => new Tag { Key = t.Key, Value = t.Value })],
                OwnerId = OwnerId,
                Acl = WriteAcl(bucket),
            };
            OnCopying(bucket, source, version, request);
            ApplyObjectLock(bucket, version, request);
            bucket.Add(version);
            OnObjectWritten(bucket, version, "ObjectCreated:Copy");
            ReplicateWrite(bucket, version);
            var result = new CopyObjectResult { ETag = version.ETag, LastModified = version.LastModified, ChecksumType = version.ChecksumType };
            SetChecksum(result, version.ChecksumAlgorithm, version.Checksum);
            return new CopyObjectOutput
            {
                CopyObjectResult = result,
                VersionId = VersionIdHeader(bucket, version),
                CopySourceVersionId = sourceBucket.Versioning is null ? null : source.VersionId,
                ServerSideEncryption = version.SseCustomerKeyMd5 is null ? version.ServerSideEncryption : null,
                SSECustomerAlgorithm = version.SseCustomerKeyMd5 is null ? null : "AES256",
                SSECustomerKeyMD5 = version.SseCustomerKeyMd5,
                SSEKMSKeyId = version.SseKmsKeyId,
                BucketKeyEnabled = version.BucketKeyEnabled,
                Expiration = LifecycleExpiration(bucket, version),
            };
        }
    }

    /// <summary>
    /// Applies a write's Object Lock headers (or the bucket's default retention) to the new version
    /// before it is stored; refuses lock headers a bucket without Object Lock can't take.
    /// </summary>
    partial void ApplyObjectLock(S3Bucket bucket, S3ObjectVersion version, IS3ObjectLockMembers request);

    /// <summary>
    /// Called under the store's lock before a copy is stored: refuses what the destination can't take,
    /// and carries over what other areas keep on the source (annotations).
    /// </summary>
    partial void OnCopying(S3Bucket bucket, S3ObjectVersion source, S3ObjectVersion version, CopyObjectRequest request);

    /// <summary>Called under the store's lock after an object version is written (notifications hook in here).</summary>
    partial void OnObjectWritten(S3Bucket bucket, S3ObjectVersion version, string eventName);

    /// <summary>Called under the store's lock after an object version is removed or a delete marker written.</summary>
    partial void OnObjectRemoved(S3Bucket bucket, S3ObjectVersion version, string eventName);

    // ------------------------------------------------------------------------------------------
    // Reading
    // ------------------------------------------------------------------------------------------

    /// <summary>The version a GetObject or HeadObject reads, or the error S3 answers instead.</summary>
    private S3ObjectVersion ReadableVersion(S3Bucket bucket, IS3ObjectRead request)
    {
        var key = CheckKey(request.Key);
        S3ObjectVersion? version;
        if (request.VersionId is { } versionId)
        {
            CheckVersionIdFormat(versionId);

            // A directory bucket keeps only the null version: no other version id could name one of its objects.
            if (bucket.IsDirectory && versionId != S3ObjectVersion.NullVersionId)
            {
                throw S3Errors.InvalidArgument("Invalid version id specified", "versionId", versionId);
            }

            version = bucket.Version(key, versionId);
            if (version is null)
            {
                throw S3Errors.NoSuchVersion(key, versionId);
            }

            if (version.IsDeleteMarker)
            {
                throw S3Errors.MethodNotAllowed(Request?.Method ?? "GET", "DeleteMarker")
                    .WithHeader("Allow", "DELETE")
                    .WithHeader("x-amz-delete-marker", "true")
                    .WithHeader("x-amz-version-id", version.VersionId)
                    .WithHeader("Last-Modified", Http.S3Wire.FormatTimestamp(version.LastModified, "rfc822"));
            }

            return version;
        }

        version = bucket.Current(key);
        if (version is null)
        {
            throw MissingKey(bucket, key);
        }

        if (version.IsDeleteMarker)
        {
            throw S3Errors.NoSuchKey(key)
                .WithHeader("x-amz-delete-marker", "true")
                .WithHeader("x-amz-version-id", version.VersionId);
        }

        return version;
    }

    /// <summary>
    /// S3 serves an SSE-KMS object only to a SigV4-signed request: one signed with SigV2 (an
    /// <c>Authorization: AWS ...</c> header, or a presigned URL's <c>AWSAccessKeyId</c>) is refused.
    /// </summary>
    private void CheckKmsSignatureVersion(S3ObjectVersion version)
    {
        if (version.ServerSideEncryption is "aws:kms" or "aws:kms:dsse"
            && Request is { } request
            && (request.Query("AWSAccessKeyId") is not null
                || (request.Header("Authorization") is { } authorization && authorization.StartsWith("AWS ", StringComparison.Ordinal))))
        {
            throw S3Errors.InvalidArgument(
                "Requests specifying Server Side Encryption with AWS KMS managed keys require AWS Signature Version 4.",
                "Authorization",
                "null");
        }
    }

    /// <summary>
    /// Fills a GetObject or HeadObject answer for <paramref name="version"/>, after the request's
    /// conditions hold, and returns the range of the data it answers (a part, a byte range, or all).
    /// </summary>
    private (long Offset, long Length) Describe(S3Bucket bucket, S3ObjectVersion version, IS3ObjectRead request, IS3ObjectHeaders output)
    {
        CheckKmsSignatureVersion(version);
        CheckReadConditions(version, request, VersionIdHeader(bucket, version));
        CheckSseCustomerKey(version, request);

        long offset = 0;
        var length = version.Size;
        var partial = false;
        if (request.PartNumber is { } partNumber)
        {
            if (request.Range is not null)
            {
                throw S3Errors.InvalidRequest("Cannot specify both Range header and partNumber query parameter");
            }

            var partCount = version.Parts?.Count ?? 1;
            if (partNumber < 1 || partNumber > 10000)
            {
                throw S3Errors.InvalidArgument("Part number must be an integer between 1 and 10000, inclusive", "partNumber", partNumber.ToString(CultureInfo.InvariantCulture));
            }

            if (partNumber > partCount)
            {
                throw new S3Exception("InvalidPartNumber", "The requested partnumber is not satisfiable", HttpStatusCode.RequestedRangeNotSatisfiable,
                    ("PartNumberRequested", partNumber.ToString(CultureInfo.InvariantCulture)), ("ActualPartCount", partCount.ToString(CultureInfo.InvariantCulture)));
            }

            if (version.Parts is { } parts)
            {
                offset = parts[partNumber - 1].Offset;
                length = parts[partNumber - 1].Size;
                output.PartsCount = parts.Count;
            }

            // A single-part object is its own part 1, answered as a part (206, Content-Range) but
            // with no PartsCount; an empty one stays a whole-object answer.
            partial = version.Parts is not null || version.Size > 0;
        }
        else if (ParseRange(request.Range, version.Size) is { } range)
        {
            offset = range.Offset;
            length = range.Length;
            partial = true;
        }

        if (partial)
        {
            output.ContentRange = length == 0
                ? $"bytes */{Invariant(version.Size)}"
                : $"bytes {Invariant(offset)}-{Invariant(offset + length - 1)}/{Invariant(version.Size)}";
        }

        output.AcceptRanges = "bytes";
        output.LastModified = version.LastModified;
        output.ContentLength = length;
        output.ETag = version.ETag;
        output.VersionId = VersionIdHeader(bucket, version);
        output.CacheControl = request.ResponseCacheControl ?? version.CacheControl;
        output.ContentDisposition = request.ResponseContentDisposition ?? version.ContentDisposition;
        output.ContentEncoding = request.ResponseContentEncoding ?? version.ContentEncoding;
        output.ContentLanguage = request.ResponseContentLanguage ?? version.ContentLanguage;
        output.ContentType = request.ResponseContentType ?? version.ContentType;
        output.Expires = request.ResponseExpires is { } expires ? Http.S3Wire.FormatTimestamp(expires, "rfc822") : version.Expires;
        output.WebsiteRedirectLocation = version.WebsiteRedirectLocation;
        output.ServerSideEncryption = version.SseCustomerKeyMd5 is null ? version.ServerSideEncryption : null;
        output.SSEKMSKeyId = version.SseKmsKeyId;
        output.BucketKeyEnabled = version.BucketKeyEnabled;
        output.SSECustomerAlgorithm = version.SseCustomerKeyMd5 is null ? null : "AES256";
        output.SSECustomerKeyMD5 = version.SseCustomerKeyMd5;
        output.Metadata = version.Metadata.Count == 0 ? null : version.Metadata.ToDictionary(m => m.Key, m => S3MetadataValues.MailSafe(m.Value), StringComparer.Ordinal);
        output.StorageClass = version.StorageClass == "STANDARD" ? null : version.StorageClass;
        output.TagCount = version.Tags.Count == 0 ? null : version.Tags.Count;
        output.ReplicationStatus = version.ReplicationStatus;
        output.Restore = RestoreHeader(version);
        if (request.ChecksumMode == "ENABLED" && version.Checksum is not null && (!partial || (request.PartNumber is not null && version.Parts is null)))
        {
            SetChecksum(output, version.ChecksumAlgorithm, version.Checksum);
            output.ChecksumType = version.ChecksumType;
        }
        else if (request.ChecksumMode == "ENABLED" && partial && request.PartNumber is not null && version.Parts is { } checkedParts
            && checkedParts[request.PartNumber.Value - 1].Checksum is { } partChecksum && version.ChecksumType == "COMPOSITE")
        {
            SetChecksum(output, version.ChecksumAlgorithm, partChecksum);
            output.ChecksumType = version.ChecksumType;
        }

        output.Expiration = LifecycleExpiration(bucket, version);
        if (version.SseKmsEncryptionContext is { } context)
        {
            // GetObject's and HeadObject's models have no member for it; S3 answers it as a header.
            ResponseHeaders["x-amz-server-side-encryption-context"] = context;
        }

        DescribeMore(bucket, version, output);
        return (offset, length);
    }

    /// <summary>Adds what other areas (Object Lock, replication, restore) answer about an object.</summary>
    partial void DescribeMore(S3Bucket bucket, S3ObjectVersion version, IS3ObjectHeaders output);

    /// <summary>Checks an SSE-C object is read with its key; answers nothing for other objects.</summary>
    partial void CheckSseCustomerKey(S3ObjectVersion version, IS3ObjectRead request);

    /// <summary>
    /// GetObject's and HeadObject's conditions, as S3 evaluates them: a failed <c>If-Match</c> (or, without
    /// one, a failed <c>If-Unmodified-Since</c>) is 412; a matching <c>If-None-Match</c> (or, without one,
    /// an unmet <c>If-Modified-Since</c>) is 304, naming the version it holds (<paramref name="versionId"/>,
    /// null in a bucket never versioned).
    /// </summary>
    private static void CheckReadConditions(S3ObjectVersion version, IS3ObjectRead request, string? versionId)
    {
        if (request.IfMatch is { } ifMatch && !ETagMatches(ifMatch, version.ETag))
        {
            throw S3Errors.PreconditionFailed("If-Match");
        }

        if (request.IfMatch is null && request.IfUnmodifiedSince is { } unmodifiedSince && version.LastModified > unmodifiedSince)
        {
            throw S3Errors.PreconditionFailed("If-Unmodified-Since");
        }

        if ((request.IfNoneMatch is { } ifNoneMatch && ETagMatches(ifNoneMatch, version.ETag))
            || (request.IfNoneMatch is null && request.IfModifiedSince is { } modifiedSince && version.LastModified <= modifiedSince))
        {
            var notModified = S3Errors.NotModified()
                .WithHeader("ETag", version.ETag)
                .WithHeader("Last-Modified", Http.S3Wire.FormatTimestamp(version.LastModified, "rfc822"));
            throw versionId is null ? notModified : notModified.WithHeader("x-amz-version-id", versionId);
        }
    }

    /// <summary>
    /// A conditional write's preconditions: <c>If-None-Match: *</c> fails when the key has a current
    /// object, <c>If-Match</c> when it has none (<c>NoSuchKey</c>) or another ETag.
    /// </summary>
    private static void CheckWriteConditions(S3Bucket bucket, string key, string? ifMatch, string? ifNoneMatch)
    {
        var current = bucket.Current(key);
        var exists = current is { IsDeleteMarker: false };
        if (ifNoneMatch is not null)
        {
            if (ifNoneMatch.Trim() != "*")
            {
                throw new S3Exception("NotImplemented", "A header you provided implies functionality that is not implemented", HttpStatusCode.NotImplemented, ("Header", "If-None-Match"));
            }

            if (exists)
            {
                throw S3Errors.PreconditionFailed("If-None-Match");
            }
        }

        if (ifMatch is not null)
        {
            if (!exists)
            {
                throw S3Errors.NoSuchKey(key);
            }

            if (!ETagMatches(ifMatch, current!.ETag))
            {
                throw S3Errors.PreconditionFailed("If-Match");
            }
        }
    }

    /// <summary>The copy source's conditions: a failed match is 412, as is a met none-match.</summary>
    private static void CheckCopySourceConditions(S3ObjectVersion source, string? ifMatch, string? ifNoneMatch, DateTime? ifModifiedSince, DateTime? ifUnmodifiedSince)
    {
        if (ifMatch is not null && !ETagMatches(ifMatch, source.ETag))
        {
            throw S3Errors.PreconditionFailed("x-amz-copy-source-If-Match");
        }

        if (ifMatch is null && ifUnmodifiedSince is { } unmodified && source.LastModified > unmodified)
        {
            throw S3Errors.PreconditionFailed("x-amz-copy-source-If-Unmodified-Since");
        }

        if (ifNoneMatch is not null && ETagMatches(ifNoneMatch, source.ETag))
        {
            throw S3Errors.PreconditionFailed("x-amz-copy-source-If-None-Match");
        }

        if (ifNoneMatch is null && ifModifiedSince is { } modified && source.LastModified <= modified)
        {
            throw S3Errors.PreconditionFailed("x-amz-copy-source-If-Modified-Since");
        }
    }

    /// <summary>Whether a conditional header's ETags (a list, or <c>*</c>) include <paramref name="etag"/>.</summary>
    internal static bool ETagMatches(string condition, string etag)
    {
        var bare = etag.Trim('"');
        foreach (var part in condition.Split(','))
        {
            var candidate = part.Trim();
            if (candidate == "*" || candidate.Trim('"') == bare || (candidate.StartsWith("W/", StringComparison.Ordinal) && candidate.Substring(2).Trim('"') == bare))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// A <c>Range: bytes=...</c> header's one range, clamped to the object; null for no range, or one
    /// S3 ignores (malformed, or several ranges). A range that starts past the end is <c>InvalidRange</c>.
    /// </summary>
    private static (long Offset, long Length)? ParseRange(string? range, long size)
    {
        if (range is null)
        {
            return null;
        }

        var text = range.Trim();
        if (!text.StartsWith("bytes=", StringComparison.OrdinalIgnoreCase) || text.Contains(',', StringComparison.Ordinal))
        {
            return null;
        }

        var spec = text.Substring(6).Trim();
        var dash = spec.IndexOf('-', StringComparison.Ordinal);
        if (dash < 0)
        {
            return null;
        }

        var startText = spec.Substring(0, dash).Trim();
        var endText = spec.Substring(dash + 1).Trim();
        if (startText.Length == 0)
        {
            // A suffix: the last n bytes.
            if (!long.TryParse(endText, NumberStyles.None, CultureInfo.InvariantCulture, out var suffix))
            {
                return null;
            }

            if (suffix == 0 || size == 0)
            {
                throw S3Errors.InvalidRange(range, size);
            }

            var length = Math.Min(suffix, size);
            return (size - length, length);
        }

        if (!long.TryParse(startText, NumberStyles.None, CultureInfo.InvariantCulture, out var start))
        {
            return null;
        }

        long end;
        if (endText.Length == 0)
        {
            end = size - 1;
        }
        else if (!long.TryParse(endText, NumberStyles.None, CultureInfo.InvariantCulture, out end) || end < start)
        {
            return null;
        }

        if (start >= size)
        {
            throw S3Errors.InvalidRange(range, size);
        }

        end = Math.Min(end, size - 1);
        return (start, end - start + 1);
    }

    // ------------------------------------------------------------------------------------------
    // Validation
    // ------------------------------------------------------------------------------------------

    /// <summary>An object key: 1 to 1024 bytes of UTF-8.</summary>
    private static string CheckKey(string? key)
    {
        if (string.IsNullOrEmpty(key))
        {
            throw S3Errors.InvalidArgument("Object key must not be empty", "key", key);
        }

        if (System.Text.Encoding.UTF8.GetByteCount(key!) > 1024)
        {
            throw new S3Exception("KeyTooLongError", "Your key is too long", HttpStatusCode.BadRequest,
                ("MaxSizeAllowed", "1024"), ("Size", System.Text.Encoding.UTF8.GetByteCount(key!).ToString(CultureInfo.InvariantCulture)));
        }

        return key!;
    }

    /// <summary>A version id S3 could have minted (or <c>null</c>); anything else is <c>InvalidArgument</c>.</summary>
    private static void CheckVersionIdFormat(string versionId)
    {
        if (versionId == S3ObjectVersion.NullVersionId)
        {
            return;
        }

        if (versionId.Length == 0 || versionId.Length > 1024 || versionId.Any(c => !(char.IsLetterOrDigit(c) && c < 128) && c is not ('.' or '_'))
            || !S3VersionIds.IsIntact(versionId))
        {
            throw S3Errors.InvalidArgument("Invalid version id specified", "versionId", versionId);
        }
    }

    /// <summary>User metadata is limited to 2 KB: names and values, in UTF-8.</summary>
    private static void CheckMetadataSize(Dictionary<string, string> metadata)
    {
        var size = metadata.Sum(m => System.Text.Encoding.UTF8.GetByteCount(m.Key) + System.Text.Encoding.UTF8.GetByteCount(m.Value));
        if (size > 2048)
        {
            throw new S3Exception("MetadataTooLarge", "Your metadata headers exceed the maximum allowed metadata size", HttpStatusCode.BadRequest,
                ("Size", size.ToString(CultureInfo.InvariantCulture)), ("MaxSizeAllowed", "2048"));
        }
    }

    private static readonly HashSet<string> StorageClasses = new(StringComparer.Ordinal)
    {
        "STANDARD", "REDUCED_REDUNDANCY", "STANDARD_IA", "ONEZONE_IA", "INTELLIGENT_TIERING", "GLACIER",
        "DEEP_ARCHIVE", "OUTPOSTS", "GLACIER_IR", "SNOW", "EXPRESS_ONEZONE", "FSX_OPENZFS", "FSX_ONTAP",
    };

    /// <summary>
    /// A write's storage class: <c>STANDARD</c> when none is given. A class S3 doesn't have, or one a
    /// general purpose bucket can't hold (S3 Express One Zone, Outposts, Snow, FSx), is
    /// <c>InvalidStorageClass</c>.
    /// </summary>
    private string CheckStorageClass(string? storageClass)
    {
        var directoryBucket = Request?.Bucket?.EndsWith("--x-s3", StringComparison.Ordinal) ?? false;
        if (storageClass is null)
        {
            return directoryBucket ? "EXPRESS_ONEZONE" : "STANDARD";
        }

        var valid = StorageClasses.Contains(storageClass)
            && (directoryBucket || storageClass is not ("EXPRESS_ONEZONE" or "OUTPOSTS" or "SNOW" or "FSX_OPENZFS" or "FSX_ONTAP"));
        return valid
            ? storageClass
            : throw new S3Exception("InvalidStorageClass", "The storage class you specified is not valid", HttpStatusCode.BadRequest,
                ("StorageClassRequested", storageClass));
    }

    /// <summary><c>Content-MD5</c>: the base64 of 16 bytes (else <c>InvalidDigest</c>) matching the body (else <c>BadDigest</c>).</summary>
    internal static void VerifyContentMd5(string? contentMd5, ReadOnlySpan<byte> data)
    {
        if (contentMd5 is null)
        {
            return;
        }

        byte[] expected;
        try
        {
            expected = Convert.FromBase64String(contentMd5.Trim());
        }
        catch (FormatException)
        {
            throw S3Errors.InvalidDigest();
        }

        if (expected.Length != 16)
        {
            throw S3Errors.InvalidDigest();
        }

        if (!expected.AsSpan().SequenceEqual(S3Checksums.Md5(data)))
        {
            throw S3Errors.BadDigest();
        }
    }

    /// <summary>
    /// The checksum a request sent (one <c>x-amz-checksum-*</c> header), checked against the data.
    /// Returns nulls when it sent none; refuses an <c>x-amz-sdk-checksum-algorithm</c> with no checksum.
    /// </summary>
    private static (string? Algorithm, string? Value) VerifyChecksums(IS3ChecksumMembers given, string? sdkAlgorithm, ReadOnlySpan<byte> data)
    {
        string? algorithm = null;
        string? value = null;
        foreach (var candidate in S3Checksums.Algorithms)
        {
            var sent = GetChecksum(given, candidate);
            if (sent is null)
            {
                continue;
            }

            if (algorithm is not null)
            {
                throw S3Errors.InvalidRequest("Expecting a single x-amz-checksum- header. Multiple checksum Types are not allowed.");
            }

            var expected = S3Checksums.ComputeBytes(candidate, data);
            byte[] sentBytes;
            try
            {
                sentBytes = Convert.FromBase64String(sent);
            }
            catch (FormatException)
            {
                throw S3Errors.InvalidRequest($"Value for {S3Checksums.HeaderName(candidate)} header is invalid.");
            }

            if (sentBytes.Length != expected.Length)
            {
                throw S3Errors.InvalidRequest($"Value for {S3Checksums.HeaderName(candidate)} header is invalid.");
            }

            if (!sentBytes.AsSpan().SequenceEqual(expected))
            {
                throw S3Errors.BadDigest($"The {candidate} you specified did not match the calculated checksum.");
            }

            algorithm = candidate;
            value = sent;
        }

        if (algorithm is null && sdkAlgorithm is not null)
        {
            _ = S3Checksums.Normalize(sdkAlgorithm)
                ?? throw S3Errors.InvalidRequest("Checksum algorithm provided is unsupported. Please try again with any of the valid types: [CRC32, CRC32C, CRC64NVME, MD5, SHA1, SHA256, SHA512, XXHASH128, XXHASH3, XXHASH64]");

            // The algorithm names a checksum the request doesn't carry (a trailer's is a header by now).
            throw S3Errors.InvalidRequest("x-amz-sdk-checksum-algorithm specified, but no corresponding x-amz-checksum-* or x-amz-trailer headers were found.");
        }

        return (algorithm, value);
    }

    internal static string? GetChecksum(IS3ChecksumMembers members, string algorithm) => algorithm switch
    {
        "CRC32" => members.ChecksumCRC32,
        "CRC32C" => members.ChecksumCRC32C,
        "CRC64NVME" => members.ChecksumCRC64NVME,
        "SHA1" => members.ChecksumSHA1,
        "SHA256" => members.ChecksumSHA256,
        "MD5" => members.ChecksumMD5,
        "SHA512" => members.ChecksumSHA512,
        "XXHASH64" => members.ChecksumXXHASH64,
        "XXHASH3" => members.ChecksumXXHASH3,
        "XXHASH128" => members.ChecksumXXHASH128,
        _ => null,
    };

    internal static void SetChecksum(IS3ChecksumMembers members, string? algorithm, string? value)
    {
        switch (algorithm)
        {
            case "CRC32": members.ChecksumCRC32 = value; break;
            case "CRC32C": members.ChecksumCRC32C = value; break;
            case "CRC64NVME": members.ChecksumCRC64NVME = value; break;
            case "SHA1": members.ChecksumSHA1 = value; break;
            case "SHA256": members.ChecksumSHA256 = value; break;
            case "MD5": members.ChecksumMD5 = value; break;
            case "SHA512": members.ChecksumSHA512 = value; break;
            case "XXHASH64": members.ChecksumXXHASH64 = value; break;
            case "XXHASH3": members.ChecksumXXHASH3 = value; break;
            case "XXHASH128": members.ChecksumXXHASH128 = value; break;
        }
    }

    /// <summary>
    /// The tags of an <c>x-amz-tagging</c> header (<c>key1=value1&amp;key2=value2</c>, URL-encoded),
    /// checked as tags are.
    /// </summary>
    private static List<Tag> ParseTagHeader(string? header)
    {
        var tags = ReadTagHeader(header);
        CheckObjectTags(tags);
        return tags;
    }

    /// <summary>The tags of an <c>x-amz-tagging</c> header as sent, unchecked.</summary>
    private static List<Tag> ReadTagHeader(string? header)
    {
        var tags = new List<Tag>();
        if (string.IsNullOrEmpty(header))
        {
            return tags;
        }

        foreach (var pair in header!.Split('&'))
        {
            if (pair.Length == 0)
            {
                continue;
            }

            var eq = pair.IndexOf('=', StringComparison.Ordinal);
            var key = Http.S3Addressing.PercentDecode((eq < 0 ? pair : pair.Substring(0, eq)).Replace('+', ' '));
            var value = eq < 0 ? string.Empty : Http.S3Addressing.PercentDecode(pair.Substring(eq + 1).Replace('+', ' '));
            tags.Add(new Tag { Key = key, Value = value });
        }

        return tags;
    }

    /// <summary>The bucket a copy source names: <c>NoSuchBucket</c> when there is none.</summary>
    private S3Bucket GetSourceBucket(string name) =>
        Store.Buckets.TryGetValue(name, out var bucket) ? bucket : throw S3Errors.NoSuchBucket(name);

    /// <summary>The version a copy reads: the current one, or the one the source names.</summary>
    private static S3ObjectVersion SourceVersion(S3Bucket bucket, string key, string? versionId)
    {
        if (versionId is not null)
        {
            CheckVersionIdFormat(versionId);
            var version = bucket.Version(key, versionId) ?? throw S3Errors.NoSuchVersion(key, versionId);
            if (version.IsDeleteMarker)
            {
                throw S3Errors.InvalidRequest("The source of a copy request may not specifically refer to a delete marker by version id.");
            }

            return version;
        }

        var current = bucket.Current(key);
        if (current is null || current.IsDeleteMarker)
        {
            throw S3Errors.NoSuchKey(key);
        }

        return current;
    }

    /// <summary>
    /// <c>x-amz-copy-source</c>: <c>bucket/key</c>, URL-encoded, with an optional leading slash and
    /// <c>?versionId=</c>.
    /// </summary>
    private static (string Bucket, string Key, string? VersionId) ParseCopySource(string? copySource)
    {
        if (string.IsNullOrEmpty(copySource))
        {
            throw S3Errors.InvalidArgument("Copy Source must mention the source bucket and key: sourcebucket/sourcekey", "x-amz-copy-source", copySource);
        }

        var text = copySource!;
        string? versionId = null;
        var question = text.IndexOf("?versionId=", StringComparison.Ordinal);
        if (question >= 0)
        {
            versionId = Http.S3Addressing.PercentDecode(text.Substring(question + "?versionId=".Length));
            text = text.Substring(0, question);
        }

        text = Http.S3Addressing.PercentDecode(text).TrimStart('/');
        var slash = text.IndexOf('/', StringComparison.Ordinal);
        if (text.Length > 0 && (slash < 0 || slash == text.Length - 1))
        {
            // A bucket with no key after it.
            throw S3Errors.InvalidArgument("Invalid copy source object key", "x-amz-copy-source", copySource);
        }

        if (slash <= 0)
        {
            throw S3Errors.InvalidArgument("Copy Source must mention the source bucket and key: sourcebucket/sourcekey", "x-amz-copy-source", copySource);
        }

        return (text.Substring(0, slash), text.Substring(slash + 1), versionId);
    }
}
