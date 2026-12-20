#pragma warning disable CA1822 // The partial method is declared on the instance.
using System.Net;
using System.Text;
using InMemoryAws.S3.Model;

namespace InMemoryAws.S3;

/// <summary>
/// Object annotations: named payloads kept on an object version (Put, Get, Delete and
/// ListObjectAnnotations), copied with the object unless a copy says <c>EXCLUDE</c>.
/// </summary>
internal sealed partial class InternalS3Client
{
    /// <summary>The most annotations one object version holds.</summary>
    private const int MaxAnnotations = 1000;

    /// <summary>The longest annotation name, in UTF-8 bytes.</summary>
    private const int MaxAnnotationNameBytes = 512;

    /// <summary>
    /// Adds an annotation to an object version, or replaces the one of the same name. A version holds
    /// at most 1,000 (<c>AnnotationLimitExceeded</c>). The payload is UTF-8 text of 1 byte to 1 MiB, and
    /// keeps the one checksum the request sent (checked against it) or the one its algorithm names.
    /// </summary>
    public override Task<PutObjectAnnotationOutput> PutObjectAnnotationAsync(PutObjectAnnotationRequest request, CancellationToken cancellationToken)
    {
        var name = CheckAnnotationName(request.AnnotationName);
        var payload = request.AnnotationPayload?.ToArray() ?? [];
        CheckAnnotationPayload(payload);
        var (algorithm, checksum) = VerifyAnnotationChecksum(request, payload);
        lock (Store.Gate)
        {
            var bucket = GetBucket(request.Bucket);
            var version = AnnotatedVersion(bucket, request.Key, request.VersionId, "PUT");
            CheckAnnotationRetention(version);
            if (version.SseCustomerKeyMd5 is not null)
            {
                throw S3Errors.InvalidRequest("Adding metadata to object with CUSTOMER_MANAGED encryption is not supported");
            }

            CheckObjectIfMatch(version, request.ObjectIfMatch);
            var annotations = version.Annotations ??= new SortedDictionary<string, S3Annotation>(S3KeyComparer.Instance);
            if (!annotations.ContainsKey(name) && annotations.Count >= MaxAnnotations)
            {
                throw new S3Exception(
                    "AnnotationLimitExceeded",
                    $"The object annotation count ({annotations.Count + 1}) exceeds the limit ({MaxAnnotations}).",
                    HttpStatusCode.BadRequest);
            }

            var annotation = new S3Annotation(payload, NowToTheSecond, S3Checksums.ETag(payload), algorithm, checksum);
            annotations[name] = annotation;
            var output = new PutObjectAnnotationOutput
            {
                Key = version.Key,
                AnnotationName = name,
                ObjectVersionId = VersionIdHeader(bucket, version),
                ETag = annotation.ETag,
                ServerSideEncryption = version.ServerSideEncryption,
            };
            SetAnnotationChecksum(output, annotation);
            return Task.FromResult(output);
        }
    }

    /// <summary>
    /// An annotation's payload; <c>NoSuchAnnotation</c> when the version has none of that name. Its
    /// checksum comes back only with <c>x-amz-checksum-mode: ENABLED</c>, the one mode S3 takes.
    /// </summary>
    public override Task<GetObjectAnnotationOutput> GetObjectAnnotationAsync(GetObjectAnnotationRequest request, CancellationToken cancellationToken)
    {
        var name = CheckAnnotationName(request.AnnotationName);
        if (request.ChecksumMode is not (null or "ENABLED"))
        {
            throw S3Errors.InvalidRequest("Value for x-amz-checksum-mode header is invalid.");
        }

        lock (Store.Gate)
        {
            var bucket = GetBucket(request.Bucket);
            var version = AnnotatedVersion(bucket, request.Key, request.VersionId, "GET");
            if (version.Annotations is null || !version.Annotations.TryGetValue(name, out var annotation))
            {
                throw new S3Exception("NoSuchAnnotation", "The specified annotation does not exist.", HttpStatusCode.NotFound);
            }

            var output = new GetObjectAnnotationOutput
            {
                AnnotationPayload = annotation.Payload,
                ContentLength = annotation.Payload.LongLength,
                ETag = annotation.ETag,
                LastModified = annotation.LastModified,
                ObjectVersionId = VersionIdHeader(bucket, version),
                ServerSideEncryption = version.ServerSideEncryption,
            };
            if (request.ChecksumMode == "ENABLED")
            {
                SetAnnotationChecksum(output, annotation);
            }

            return Task.FromResult(output);
        }
    }

    /// <summary>Removes an annotation; removing one the version doesn't have succeeds.</summary>
    public override Task<DeleteObjectAnnotationOutput> DeleteObjectAnnotationAsync(DeleteObjectAnnotationRequest request, CancellationToken cancellationToken)
    {
        var name = CheckAnnotationName(request.AnnotationName);
        lock (Store.Gate)
        {
            var bucket = GetBucket(request.Bucket);
            var version = AnnotatedVersion(bucket, request.Key, request.VersionId, "DELETE");
            CheckAnnotationRetention(version);
            CheckObjectIfMatch(version, request.ObjectIfMatch);
            version.Annotations?.Remove(name);
            return Task.FromResult(new DeleteObjectAnnotationOutput());
        }
    }

    /// <summary>
    /// A version's annotations in name order, under an optional prefix, paged by
    /// <c>MaxAnnotationResults</c> (1,000 by default); <c>AnnotationCount</c> counts the page.
    /// </summary>
    public override Task<ListObjectAnnotationsOutput> ListObjectAnnotationsAsync(ListObjectAnnotationsRequest request, CancellationToken cancellationToken)
    {
        if (request.AnnotationPrefix is { } annotationPrefix && !IsAnnotationName(annotationPrefix))
        {
            throw new S3Exception("InvalidPrefix", "The annotation prefix you have provided is invalid.", HttpStatusCode.BadRequest);
        }

        if (request.MaxAnnotationResults is < 1 or > MaxAnnotations)
        {
            throw S3Errors.InvalidArgument("Argument max-annotation-results must be an integer between 1 and 1000", "max-annotation-results",
                request.MaxAnnotationResults.Value.ToString(System.Globalization.CultureInfo.InvariantCulture));
        }

        var max = request.MaxAnnotationResults ?? MaxAnnotations;
        lock (Store.Gate)
        {
            var bucket = GetBucket(request.Bucket);
            var version = AnnotatedVersion(bucket, request.Key, request.VersionId, "GET");
            var after = DecodeAnnotationToken(request.ContinuationToken);
            var matching = (version.Annotations ?? Enumerable.Empty<KeyValuePair<string, S3Annotation>>())
                .Where(a => request.AnnotationPrefix is null || a.Key.StartsWith(request.AnnotationPrefix, StringComparison.Ordinal))
                .Where(a => after is null || S3KeyComparer.Instance.Compare(a.Key, after) > 0)
                .ToList();
            var page = matching.Take(max).ToList();
            return Task.FromResult(new ListObjectAnnotationsOutput
            {
                Bucket = bucket.Name,
                Key = version.Key,
                ObjectVersionId = VersionIdHeader(bucket, version),
                AnnotationPrefix = request.AnnotationPrefix,
                MaxAnnotationResults = max,
                AnnotationCount = page.Count,
                ContinuationToken = request.ContinuationToken,
                NextContinuationToken = page.Count < matching.Count ? EncodeAnnotationToken(page[^1].Key) : null,
                Annotations = [.. page.Select(a => new AnnotationEntry
                {
                    AnnotationName = a.Key,
                    LastModified = a.Value.LastModified,
                    ETag = a.Value.ETag,
                    Size = a.Value.Payload.LongLength,
                })],
            });
        }
    }

    /// <summary>
    /// The object version an annotation request names: the current version, or the one its version id
    /// names. A key with no object (or a current delete marker) is <c>NoSuchKey</c>; a delete marker
    /// named by its version id is <c>MethodNotAllowed</c>.
    /// </summary>
    private static S3ObjectVersion AnnotatedVersion(S3Bucket bucket, string? key, string? versionId, string method)
    {
        var checkedKey = CheckKey(key);
        if (versionId is not null)
        {
            CheckVersionIdFormat(versionId);
            var version = bucket.Version(checkedKey, versionId) ?? throw S3Errors.NoSuchVersion(checkedKey, versionId);
            return version.IsDeleteMarker ? throw S3Errors.MethodNotAllowed(method, "DeleteMarker") : version;
        }

        var current = bucket.Current(checkedKey);
        return current is null || current.IsDeleteMarker ? throw S3Errors.NoSuchKey(checkedKey) : current;
    }

    /// <summary>
    /// Put and DeleteObjectAnnotation's <c>x-amz-object-if-match</c>: the annotated version's ETag must
    /// be one it names (<c>PreconditionFailed</c> otherwise).
    /// </summary>
    private static void CheckObjectIfMatch(S3ObjectVersion version, string? objectIfMatch)
    {
        if (objectIfMatch is not null && !ETagMatches(objectIfMatch, version.ETag))
        {
            throw S3Errors.PreconditionFailed("x-amz-object-if-match");
        }
    }

    /// <summary>
    /// A version under an Object Lock retention in force (either mode; the bypass header doesn't lift it)
    /// takes no annotation writes: adding or deleting one is <c>AccessDenied</c>.
    /// </summary>
    private void CheckAnnotationRetention(S3ObjectVersion version)
    {
        if (version.RetentionInForce(Now))
        {
            throw S3Errors.AccessDenied("Access Denied because object protected by object lock retention.");
        }
    }

    /// <summary>
    /// An annotation name: given (<c>UserAnnotationNameMustBeSpecified</c>), at most 512 bytes
    /// (<c>AnnotationNameTooLong</c>), not starting with <c>aws</c> or <c>s3</c> in any case, and made
    /// of letters and decimal digits of any script, <c>.</c>, <c>-</c> and <c>_</c> (<c>InvalidAnnotation</c>).
    /// </summary>
    private static string CheckAnnotationName(string? name)
    {
        if (string.IsNullOrEmpty(name))
        {
            throw new S3Exception("UserAnnotationNameMustBeSpecified", "You must specify a user annotation name.", HttpStatusCode.BadRequest);
        }

        var size = Encoding.UTF8.GetByteCount(name);
        if (size > MaxAnnotationNameBytes)
        {
            throw new S3Exception("AnnotationNameTooLong", "Your annotation name is too long.", HttpStatusCode.BadRequest,
                ("Size", size.ToString(System.Globalization.CultureInfo.InvariantCulture)),
                ("MaxSizeAllowed", MaxAnnotationNameBytes.ToString(System.Globalization.CultureInfo.InvariantCulture)));
        }

        if (name!.StartsWith("aws", StringComparison.OrdinalIgnoreCase) || name.StartsWith("s3", StringComparison.OrdinalIgnoreCase))
        {
            throw new S3Exception("InvalidAnnotation", "Your annotation name cannot start with 'aws' or 's3'.", HttpStatusCode.BadRequest);
        }

        if (!IsAnnotationName(name))
        {
            throw new S3Exception("InvalidAnnotation", "Your annotation name contains invalid characters.", HttpStatusCode.BadRequest);
        }

        return name;
    }

    /// <summary>Whether every character is a letter or decimal digit of any script, <c>.</c>, <c>-</c> or <c>_</c>.</summary>
    private static bool IsAnnotationName(string text)
    {
        for (var i = 0; i < text.Length; i++)
        {
            if (text[i] is '.' or '-' or '_')
            {
                continue;
            }

            var category = System.Globalization.CharUnicodeInfo.GetUnicodeCategory(text, i);
            if (category is not (System.Globalization.UnicodeCategory.UppercaseLetter or System.Globalization.UnicodeCategory.LowercaseLetter
                or System.Globalization.UnicodeCategory.TitlecaseLetter or System.Globalization.UnicodeCategory.ModifierLetter
                or System.Globalization.UnicodeCategory.OtherLetter or System.Globalization.UnicodeCategory.DecimalDigitNumber))
            {
                return false;
            }

            if (char.IsHighSurrogate(text[i]))
            {
                i++;
            }
        }

        return true;
    }

    /// <summary>The most bytes an annotation payload holds: 1 MiB.</summary>
    private const int MaxAnnotationPayloadBytes = 1024 * 1024;

    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    /// <summary>
    /// An annotation payload: 1 byte (<c>EntityTooSmall</c>) to 1 MiB (<c>EntityTooLarge</c>) of UTF-8
    /// text (HTTP 415 <c>UnsupportedMediaType</c> otherwise).
    /// </summary>
    private static void CheckAnnotationPayload(byte[] payload)
    {
        if (payload.Length == 0)
        {
            throw new S3Exception("EntityTooSmall", "Your proposed upload is smaller than the minimum allowed size", HttpStatusCode.BadRequest,
                ("ProposedSize", "0"), ("MinSizeAllowed", "1"));
        }

        if (payload.Length > MaxAnnotationPayloadBytes)
        {
            throw S3Errors.EntityTooLarge(payload.Length, MaxAnnotationPayloadBytes);
        }

        try
        {
            StrictUtf8.GetCharCount(payload);
        }
        catch (DecoderFallbackException)
        {
            throw new S3Exception("UnsupportedMediaType", "The request payload contains an unsupported media type.", HttpStatusCode.UnsupportedMediaType);
        }
    }

    /// <summary>
    /// The checksum an annotation keeps: the one <c>x-amz-checksum-*</c> header sent, which must match
    /// the payload (<c>BadDigest</c>), or else the one its <c>x-amz-sdk-checksum-algorithm</c> names,
    /// computed; nulls when the request named neither.
    /// </summary>
    private static (string? Algorithm, string? Value) VerifyAnnotationChecksum(PutObjectAnnotationRequest request, byte[] payload)
    {
        string? algorithm = null;
        string? value = null;
        foreach (var candidate in S3Checksums.AllAlgorithms)
        {
            var sent = AnnotationChecksum(request, candidate);
            if (sent is null)
            {
                continue;
            }

            if (algorithm is not null)
            {
                throw S3Errors.InvalidRequest("Expecting a single x-amz-checksum- header. Multiple checksum Types are not allowed.");
            }

            var expected = S3Checksums.ComputeBytes(candidate, payload);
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

        if (algorithm is null && request.ChecksumAlgorithm is { } named)
        {
            algorithm = S3Checksums.AllAlgorithms.FirstOrDefault(a => string.Equals(a, named, StringComparison.OrdinalIgnoreCase))
                ?? throw S3Errors.InvalidRequest("Checksum algorithm provided is unsupported. Please try again with any of the valid types: [CRC32, CRC32C, CRC64NVME, MD5, SHA1, SHA256, SHA512, XXHASH128, XXHASH3, XXHASH64]");
            value = S3Checksums.Compute(algorithm, payload);
        }

        return (algorithm, value);
    }

    private static string? AnnotationChecksum(PutObjectAnnotationRequest request, string algorithm) => algorithm switch
    {
        "CRC32" => request.ChecksumCRC32,
        "CRC32C" => request.ChecksumCRC32C,
        "CRC64NVME" => request.ChecksumCRC64NVME,
        "MD5" => request.ChecksumMD5,
        "SHA1" => request.ChecksumSHA1,
        "SHA256" => request.ChecksumSHA256,
        "SHA512" => request.ChecksumSHA512,
        "XXHASH128" => request.ChecksumXXHASH128,
        "XXHASH3" => request.ChecksumXXHASH3,
        "XXHASH64" => request.ChecksumXXHASH64,
        _ => null,
    };

    /// <summary>Sets the annotation's checksum, if it keeps one, on Put or GetObjectAnnotation's answer.</summary>
    private static void SetAnnotationChecksum(PutObjectAnnotationOutput output, S3Annotation annotation)
    {
        if (annotation.ChecksumAlgorithm is null)
        {
            return;
        }

        output.ChecksumType = "FULL_OBJECT";
        switch (annotation.ChecksumAlgorithm)
        {
            case "CRC32": output.ChecksumCRC32 = annotation.Checksum; break;
            case "CRC32C": output.ChecksumCRC32C = annotation.Checksum; break;
            case "CRC64NVME": output.ChecksumCRC64NVME = annotation.Checksum; break;
            case "MD5": output.ChecksumMD5 = annotation.Checksum; break;
            case "SHA1": output.ChecksumSHA1 = annotation.Checksum; break;
            case "SHA256": output.ChecksumSHA256 = annotation.Checksum; break;
            case "SHA512": output.ChecksumSHA512 = annotation.Checksum; break;
            case "XXHASH128": output.ChecksumXXHASH128 = annotation.Checksum; break;
            case "XXHASH3": output.ChecksumXXHASH3 = annotation.Checksum; break;
            case "XXHASH64": output.ChecksumXXHASH64 = annotation.Checksum; break;
        }
    }

    /// <inheritdoc cref="SetAnnotationChecksum(PutObjectAnnotationOutput, S3Annotation)"/>
    private static void SetAnnotationChecksum(GetObjectAnnotationOutput output, S3Annotation annotation)
    {
        if (annotation.ChecksumAlgorithm is null)
        {
            return;
        }

        output.ChecksumType = "FULL_OBJECT";
        switch (annotation.ChecksumAlgorithm)
        {
            case "CRC32": output.ChecksumCRC32 = annotation.Checksum; break;
            case "CRC32C": output.ChecksumCRC32C = annotation.Checksum; break;
            case "CRC64NVME": output.ChecksumCRC64NVME = annotation.Checksum; break;
            case "MD5": output.ChecksumMD5 = annotation.Checksum; break;
            case "SHA1": output.ChecksumSHA1 = annotation.Checksum; break;
            case "SHA256": output.ChecksumSHA256 = annotation.Checksum; break;
            case "SHA512": output.ChecksumSHA512 = annotation.Checksum; break;
            case "XXHASH128": output.ChecksumXXHASH128 = annotation.Checksum; break;
            case "XXHASH3": output.ChecksumXXHASH3 = annotation.Checksum; break;
            case "XXHASH64": output.ChecksumXXHASH64 = annotation.Checksum; break;
        }
    }

    /// <summary>What ListObjectAnnotations' continuation tokens start with, so it knows the ones it issued.</summary>
    private const string AnnotationTokenPrefix = "annotation:";

    private static string EncodeAnnotationToken(string after) => EncodeToken(AnnotationTokenPrefix + after);

    /// <summary>The name a continuation token resumes after; one S3 didn't issue is <c>InvalidArgument</c>.</summary>
    private static string? DecodeAnnotationToken(string? token)
    {
        var decoded = DecodeToken(token);
        if (decoded is null)
        {
            return null;
        }

        return decoded.StartsWith(AnnotationTokenPrefix, StringComparison.Ordinal)
            ? decoded.Substring(AnnotationTokenPrefix.Length)
            : throw S3Errors.InvalidArgument("The continuation token provided is incorrect", "continuation-token", token);
    }

    /// <summary>
    /// Before a copy is stored: a directory bucket refuses what it can't take (annotations among them,
    /// unless the <c>AnnotationDirective</c> is <c>EXCLUDE</c>), and the copy takes the source's
    /// annotations unless its <c>AnnotationDirective</c> is <c>EXCLUDE</c>.
    /// </summary>
    partial void OnCopying(S3Bucket bucket, S3ObjectVersion source, S3ObjectVersion version, CopyObjectRequest request)
    {
        CheckDirectoryCopy(bucket, source, request);
        if (request.AnnotationDirective is not (null or "COPY" or "EXCLUDE"))
        {
            throw S3Errors.InvalidArgument("The annotation directive is not valid. Valid values are COPY and EXCLUDE.", "x-amz-object-annotation-directive", request.AnnotationDirective);
        }

        // A directory bucket holds no annotations: a copy must leave them behind (EXCLUDE).
        if (bucket.IsDirectory && (request.AnnotationDirective == "COPY" || (request.AnnotationDirective is null && source.Annotations is { Count: > 0 })))
        {
            throw new S3Exception("NotImplemented", "Annotations are not supported for S3 directory buckets.", HttpStatusCode.NotImplemented);
        }

        if (request.AnnotationDirective != "EXCLUDE" && source.Annotations is { Count: > 0 } annotations)
        {
            version.Annotations = new SortedDictionary<string, S3Annotation>(annotations, S3KeyComparer.Instance);
        }
    }
}

/// <summary>
/// One annotation on an object version: its payload, when it was written, its ETag, and the checksum
/// it keeps (its algorithm and base64 value), if any.
/// </summary>
internal sealed record S3Annotation(byte[] Payload, DateTime LastModified, string ETag, string? ChecksumAlgorithm = null, string? Checksum = null);

/// <summary>What an object version keeps for annotations.</summary>
internal sealed partial class S3ObjectVersion
{
    /// <summary>The version's annotations by name, in name order; null until one is put.</summary>
    public SortedDictionary<string, S3Annotation>? Annotations { get; set; }
}
