using System.Globalization;
using System.Text.Json;
using Amazon.S3;
using Amazon.S3.Model;
using InMemoryAws.Http;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite;

/// <summary>
/// What the generated S3 scenario families share (<c>s3-csv-*</c>, <c>s3-csvcols-*</c>,
/// <c>s3-objver-*</c>, <c>s3-old-*</c>, <c>s3-txtsim-*</c>): a bucket "estate" built from the same
/// few sub-resource calls (tags, versioning, default encryption, the public access block, a
/// deny-insecure-transport policy), errors read as botocore reads them, and the server-clock barrier.
/// Each family's own seed data and setup are in <c>S3Fidelity.&lt;Family&gt;.cs</c>, built on these.
/// </summary>
public static partial class S3Fidelity
{
    /// <summary>
    /// A scenario's bucket: <see cref="CreateBucket"/> (emptied and deleted at cleanup), then, in the
    /// order the checks make the calls, PutBucketTagging (when <paramref name="tags"/> is given),
    /// PutBucketVersioning Enabled, PutBucketEncryption with one key-less default rule of
    /// <paramref name="sseAlgorithm"/> (<c>aws:kms</c> or <c>AES256</c>), PutPublicAccessBlock with
    /// all four flags, and PutBucketPolicy with <see cref="DenyInsecureTransportPolicy"/>.
    /// </summary>
    public static async Task<string> ScenarioBucket(
        FidelityContext ctx,
        string prefix,
        IReadOnlyList<(string Key, string Value)>? tags = null,
        bool versioned = true,
        string? sseAlgorithm = null,
        bool blockPublicAccess = false,
        bool denyInsecureTransport = false)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        var s3 = ctx.S3;
        var bucket = await CreateBucket(ctx, prefix);
        if (tags is not null)
        {
            await s3.PutBucketTaggingAsync(new PutBucketTaggingRequest
            {
                BucketName = bucket,
                TagSet = [.. tags.Select(t => new Tag { Key = t.Key, Value = t.Value })],
            });
        }

        if (versioned)
        {
            await PutVersioning(s3, bucket, "Enabled");
        }

        if (sseAlgorithm is not null)
        {
            await s3.PutBucketEncryptionAsync(new PutBucketEncryptionRequest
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
                                ServerSideEncryptionAlgorithm = new ServerSideEncryptionMethod(sseAlgorithm),
                            },
                        },
                    ],
                },
            });
        }

        if (blockPublicAccess)
        {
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
        }

        if (denyInsecureTransport)
        {
            await s3.PutBucketPolicyAsync(new PutBucketPolicyRequest { BucketName = bucket, Policy = DenyInsecureTransportPolicy(bucket) });
        }

        return bucket;
    }

    /// <summary>
    /// <c>s3.put_bucket_versioning(Bucket=bucket, VersioningConfiguration={"Status": status})</c>. The
    /// .NET SDK sends one of its own constants for a status that matches one but for case (it would send
    /// <c>Enabled</c> for <c>enabled</c>), and boto3 sends the status as given; so a status other than
    /// <c>Enabled</c> or <c>Suspended</c> is sent over raw HTTP, a refusal raised as the SDK raises it.
    /// </summary>
    public static async Task PutVersioning(IAmazonS3 s3, string bucket, string status, FidelityContext? ctx = null)
    {
        ArgumentNullException.ThrowIfNull(s3);
        if (status is "Enabled" or "Suspended")
        {
            await s3.PutBucketVersioningAsync(new PutBucketVersioningRequest
            {
                BucketName = bucket,
                VersioningConfig = new S3BucketVersioningConfig { Status = status == "Enabled" ? VersionStatus.Enabled : VersionStatus.Suspended },
            });
            return;
        }

        ctx ??= FidelityContext.Current;
        var body = "<VersioningConfiguration xmlns=\"http://s3.amazonaws.com/doc/2006-03-01/\"><Status>"
            + System.Security.SecurityElement.Escape(status) + "</Status></VersioningConfiguration>";
        var (httpStatus, code, message) = await Raw(ctx, "PUT", $"{bucket}?versioning", body);
        if (httpStatus >= 300)
        {
            throw new AmazonS3Exception(message, Amazon.Runtime.ErrorType.Sender, code, null, (System.Net.HttpStatusCode)httpStatus);
        }
    }

    /// <summary>
    /// <c>_ssl_policy(bucket)</c>: the statement CDK's <c>enforceSSL: true</c> synthesises, denying every
    /// action over plain HTTP, as JSON.
    /// </summary>
    public static string DenyInsecureTransportPolicy(string bucket) => JsonSerializer.Serialize(new
    {
        Version = "2012-10-17",
        Statement = new[]
        {
            new
            {
                Effect = "Deny",
                Principal = new { AWS = "*" },
                Action = "s3:*",
                Resource = new[] { $"arn:aws:s3:::{bucket}", $"arn:aws:s3:::{bucket}/*" },
                Condition = new { Bool = new Dictionary<string, string> { ["aws:SecureTransport"] = "false" } },
            },
        },
    });

    /// <summary>
    /// <c>(exc.response["Error"]["Code"], ResponseMetadata.HTTPStatusCode, Error.Message)</c> of the
    /// refusal <paramref name="call"/> raises, as botocore reports it: a bodiless refusal (a HEAD's, a
    /// 304) has the status as its code and the reason phrase as its message. A success fails the check.
    /// </summary>
    public static async Task<(string? Code, int Status, string? Message)> BotoError(Func<Task> call, string? whenSucceeded = null)
    {
        var error = await Error(call, whenSucceeded ?? "the call succeeded; real AWS rejects it, so there is no error code");
        var (code, message) = Botocore(error);
        return (code, (int)error.StatusCode, message);
    }

    /// <summary>
    /// A request for an object sent again over raw HTTP (path style, unsigned), for what botocore keeps
    /// of an error response and the .NET SDK drops: its headers and the error document's other members
    /// (<c>Method</c>, <c>ResourceType</c>, ...). <paramref name="query"/> is the query string without
    /// its <c>?</c> (<c>tagging</c>, <c>attributes</c>, <c>versionId=...</c>).
    /// </summary>
    public static async Task<RawS3Answer> RawObject(
        FidelityContext ctx,
        HttpMethod method,
        string bucket,
        string key,
        string? query = null,
        IReadOnlyDictionary<string, string>? headers = null)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        var path = $"{bucket}/{Uri.EscapeDataString(key)}" + (string.IsNullOrEmpty(query) ? string.Empty : "?" + query);
        using var request = new HttpRequestMessage(method, new Uri(path, UriKind.Relative));
        foreach (var (name, value) in headers ?? new Dictionary<string, string>())
        {
            request.Headers.TryAddWithoutValidation(name, value);
        }

        using var response = await ctx.RawHttpClient(AwsServiceType.S3).SendAsync(request, ctx.CancellationToken);
        var answered = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var header in response.Headers.Concat(response.Content.Headers))
        {
            answered[header.Key.ToLowerInvariant()] = string.Join(", ", header.Value);
        }

        var body = await response.Content.ReadAsByteArrayAsync(ctx.CancellationToken);
        return new RawS3Answer((int)response.StatusCode, answered, body, body.Length == 0 || (int)response.StatusCode < 300 ? null : XmlFields(body));
    }

    /// <summary>
    /// <c>_after_second(s3, bucket, stamp)</c>: waits until the server clock (a HeadBucket's
    /// <c>Date</c>) is strictly past <paramref name="stamp"/>'s second, polling every 0.25 s of virtual
    /// time, so two writes get distinct one-second <c>LastModified</c> values.
    /// </summary>
    public static async Task AfterSecond(FidelityContext ctx, string bucket, DateTime stamp, double deadlineSeconds = 30.0)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        var clock = FidelityTime.StartNew();
        DateTime? last = null;
        while (clock.Elapsed.TotalSeconds < deadlineSeconds)
        {
            last = await ServerNow(ctx, ctx.Region, bucket);
            if (WholeSeconds(last.Value) > WholeSeconds(Utc(stamp)))
            {
                return;
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(0.25), ctx.CancellationToken);
        }

        throw Fail($"the server clock never passed {Utc(stamp).ToString("o", CultureInfo.InvariantCulture)} within {deadlineSeconds}s; last Date header read {Py.Repr(last?.ToString("o", CultureInfo.InvariantCulture))}");
    }

    /// <summary><c>s3.head_object(Bucket=bucket, Key=key, VersionId=version_id)["LastModified"]</c>.</summary>
    public static async Task<DateTime> LastModified(IAmazonS3 s3, string bucket, string key, string? versionId = null)
    {
        ArgumentNullException.ThrowIfNull(s3);
        var head = await s3.GetObjectMetadataAsync(new GetObjectMetadataRequest { BucketName = bucket, Key = key, VersionId = versionId });
        return Utc(head.LastModified);
    }

    /// <summary>
    /// <c>s3.get_object(Bucket=bucket, Key=key, **kwargs)</c> with <paramref name="configure"/> setting
    /// the extra arguments.
    /// </summary>
    public static Task<GetObjectResponse> GetObject(IAmazonS3 s3, string bucket, string key, Action<GetObjectRequest>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(s3);
        var request = new GetObjectRequest { BucketName = bucket, Key = key };
        configure?.Invoke(request);
        return s3.GetObjectAsync(request);
    }

    /// <summary>
    /// <c>s3.head_object(Bucket=bucket, Key=key, **kwargs)</c> with <paramref name="configure"/> setting
    /// the extra arguments.
    /// </summary>
    public static Task<GetObjectMetadataResponse> HeadObject(IAmazonS3 s3, string bucket, string key, Action<GetObjectMetadataRequest>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(s3);
        var request = new GetObjectMetadataRequest { BucketName = bucket, Key = key };
        configure?.Invoke(request);
        return s3.GetObjectMetadataAsync(request);
    }

    /// <summary>
    /// <c>s3.put_object(Bucket=bucket, Key=key, Body=body)</c> with no <c>ContentType</c>: boto3 sends
    /// none, so S3 stores its default, <c>binary/octet-stream</c>; the .NET SDK would send one it guessed
    /// from the key's extension. So the request is sent over raw HTTP (path style, unsigned), with the
    /// CRC32 boto3 adds by default. Returns the ETag and VersionId S3 answered.
    /// </summary>
    public static async Task<PutObjectResponse> PutWithoutContentType(FidelityContext ctx, string bucket, string key, byte[] body)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        ArgumentNullException.ThrowIfNull(body);
        using var request = new HttpRequestMessage(HttpMethod.Put, new Uri($"{bucket}/{Quote(key, "/~")}", UriKind.Relative))
        {
            Content = new ByteArrayContent(body),
        };
        request.Headers.TryAddWithoutValidation("x-amz-checksum-crc32", Crc32B64(body));
        using var response = await ctx.RawHttpClient(AwsServiceType.S3).SendAsync(request, ctx.CancellationToken);
        Ensure(response.IsSuccessStatusCode, $"PutObject of {Py.Repr(key)} with no Content-Type answered HTTP {(int)response.StatusCode}");
        string? Header(string name) => response.Headers.TryGetValues(name, out var values) ? string.Join(", ", values) : null;
        return new PutObjectResponse
        {
            HttpStatusCode = response.StatusCode,
            ETag = Header("ETag"),
            VersionId = Header("x-amz-version-id"),
            ChecksumCRC32 = Header("x-amz-checksum-crc32"),
        };
    }

    /// <summary>
    /// <c>generate_presigned_url("get_object", ...)</c> from a SigV2 (<c>signature_version="s3"</c>),
    /// path-style client: <c>AWSAccessKeyId</c>, <c>Signature</c> (the base64 HMAC-SHA1 of
    /// <c>GET\n\n\n{expires}\n/{bucket}/{key}</c>) and <c>Expires</c>, valid for <paramref name="expiresIn"/>
    /// seconds from the cloud's current time.
    /// </summary>
    public static string PresignV2Get(FidelityContext ctx, string bucket, string key, int expiresIn)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        var expires = ctx.Time.GetUtcNow().ToUnixTimeSeconds() + expiresIn;
        var path = $"/{bucket}/{Quote(key, "/~")}";
        var stringToSign = $"GET\n\n\n{expires.ToString(CultureInfo.InvariantCulture)}\n{path}";
        var signature = Convert.ToBase64String(System.Security.Cryptography.HMACSHA1.HashData(
            System.Text.Encoding.UTF8.GetBytes(SecretKey), System.Text.Encoding.UTF8.GetBytes(stringToSign)));
        return $"https://s3.{ctx.Region}.amazonaws.com{path}?AWSAccessKeyId={Quote(AccessKey, "~")}"
            + $"&Signature={Quote(signature, "~")}&Expires={expires.ToString(CultureInfo.InvariantCulture)}";
    }

    /// <summary>
    /// <c>{k: v for k, v in resp.items() if k.startswith("Checksum")}</c> of a GetObject response: the
    /// checksum members botocore reports (those S3 answered) and <c>ChecksumType</c>.
    /// </summary>
    public static Dictionary<string, string> ChecksumMembers(GetObjectResponse response)
    {
        ArgumentNullException.ThrowIfNull(response);
        var members = new Dictionary<string, string>(StringComparer.Ordinal);
        void Add(string name, string? value)
        {
            if (!string.IsNullOrEmpty(value))
            {
                members[name] = value;
            }
        }

        Add("ChecksumCRC32", response.ChecksumCRC32);
        Add("ChecksumCRC32C", response.ChecksumCRC32C);
        Add("ChecksumCRC64NVME", response.ChecksumCRC64NVME);
        Add("ChecksumSHA1", response.ChecksumSHA1);
        Add("ChecksumSHA256", response.ChecksumSHA256);
        Add("ChecksumType", response.ChecksumType?.Value);
        return members;
    }
}

/// <summary>
/// A raw S3 answer: the status, the headers (lower-case names, as botocore's
/// <c>ResponseMetadata.HTTPHeaders</c>), the body and, for an error, the error document's members by
/// name (<c>exc.response["Error"]</c>); <see cref="Error"/> is null for a success, an empty body or one
/// that is not XML.
/// </summary>
public sealed record RawS3Answer(int Status, Dictionary<string, string> Headers, byte[] Body, Dictionary<string, string>? Error)
{
    /// <summary><c>headers.get(name)</c>.</summary>
    public string? Header(string name) => Headers.GetValueOrDefault(name);

    /// <summary><c>err.get(name)</c>.</summary>
    public string? Member(string name) => Error?.GetValueOrDefault(name);
}
