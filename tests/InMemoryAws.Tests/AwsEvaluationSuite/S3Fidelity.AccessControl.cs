using System.Text.Json;
using System.Text.Json.Nodes;
using Amazon.S3;
using Amazon.S3.Model;
using InMemoryAws.Http;

namespace InMemoryAws.Tests.AwsEvaluationSuite;

/// <summary>
/// What the access control ports share (ACLs, Object Ownership, Block Public Access and bucket
/// policies): the <c>s3-oc-*</c> checks' <c>_create</c>, <c>_new_bucket</c>, <c>_rules</c> and
/// <c>_grants</c>, ACLs of many grants, grants as the checks compare them, and the hardened bucket
/// (versioned, SSE-S3, every public access block on, an enforce-TLS deny policy) the estate checks
/// (<c>s3-csvcols-*</c>, the tenant and TLS checks) build.
/// </summary>
public static partial class S3Fidelity
{
    /// <summary>
    /// <c>_create(ctx, s3, bucket, **create_kwargs)</c>: CreateBucket with the region's
    /// <c>LocationConstraint</c> (none in <c>us-east-1</c>), and whatever <paramref name="configure"/>
    /// adds (<c>ObjectOwnership</c>, <c>ACL</c>, grant headers); the caller owns the teardown.
    /// </summary>
    public static Task<PutBucketResponse> CreateNamedBucket(FidelityContext ctx, string bucket, Action<PutBucketRequest>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        var request = new PutBucketRequest { BucketName = bucket, UseClientRegion = false };
        if (ctx.Region != "us-east-1")
        {
            request.PutBucketConfiguration = new PutBucketConfiguration { LocationConstraint = new BucketLocationConstraint(ctx.Region) };
        }

        configure?.Invoke(request);
        return ctx.S3.PutBucketAsync(request);
    }

    /// <summary>
    /// <c>_new_bucket(ctx, s3, prefix, **create_kwargs)</c>: <see cref="CreateNamedBucket"/> under a
    /// fresh name, emptied and deleted at cleanup.
    /// </summary>
    public static async Task<string> NewBucket(FidelityContext ctx, string prefix, Action<PutBucketRequest> configure)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        var name = FidelityContext.UniqueName(prefix);
        await CreateNamedBucket(ctx, name, configure);
        ctx.OnCleanup(() => EmptyAndDelete(ctx.S3, name));
        return name;
    }

    /// <summary>
    /// The usual setup of the ACL checks: a bucket with <paramref name="objectOwnership"/> (none: S3's
    /// default), tagged <c>{tagKey: check}</c> when <paramref name="check"/> is given, and versioned when
    /// asked; emptied and deleted at cleanup.
    /// </summary>
    public static async Task<string> AclBucket(FidelityContext ctx, string prefix, string? check, ObjectOwnership? objectOwnership = null, bool versioned = false, string tagKey = "sim2real")
    {
        ArgumentNullException.ThrowIfNull(ctx);
        var bucket = await NewBucket(ctx, prefix, r => r.ObjectOwnership = objectOwnership);
        if (check is not null)
        {
            await TagBucket(ctx.S3, bucket, check, tagKey);
        }

        if (versioned)
        {
            await EnableVersioning(ctx.S3, bucket);
        }

        return bucket;
    }

    /// <summary><c>s3.put_bucket_tagging(Bucket=bucket, Tagging={"TagSet": [{"Key": key, "Value": value}]})</c>.</summary>
    public static Task TagBucket(IAmazonS3 s3, string bucket, string value, string key = "sim2real")
    {
        ArgumentNullException.ThrowIfNull(s3);
        return s3.PutBucketTaggingAsync(new PutBucketTaggingRequest { BucketName = bucket, TagSet = [new Tag { Key = key, Value = value }] });
    }

    /// <summary><c>s3.put_bucket_versioning(Bucket=bucket, VersioningConfiguration={"Status": "Enabled"})</c>.</summary>
    public static Task EnableVersioning(IAmazonS3 s3, string bucket)
    {
        ArgumentNullException.ThrowIfNull(s3);
        return s3.PutBucketVersioningAsync(new PutBucketVersioningRequest
        {
            BucketName = bucket,
            VersioningConfig = new S3BucketVersioningConfig { Status = VersionStatus.Enabled },
        });
    }

    /// <summary><c>_rules(s3, bucket)</c>: GetBucketOwnershipControls as the list of ObjectOwnership values it carries.</summary>
    public static async Task<List<string?>> OwnershipRules(IAmazonS3 s3, string bucket)
    {
        ArgumentNullException.ThrowIfNull(s3);
        var response = await s3.GetBucketOwnershipControlsAsync(new GetBucketOwnershipControlsRequest { BucketName = bucket });
        return [.. (response.OwnershipControls?.Rules ?? []).Select(r => r.ObjectOwnership?.Value)];
    }

    /// <summary><c>s3.put_bucket_ownership_controls(Bucket=bucket, OwnershipControls={"Rules": [{"ObjectOwnership": value}]})</c>.</summary>
    public static Task PutOwnership(IAmazonS3 s3, string bucket, string value)
    {
        ArgumentNullException.ThrowIfNull(s3);
        return s3.PutBucketOwnershipControlsAsync(new PutBucketOwnershipControlsRequest
        {
            BucketName = bucket,
            OwnershipControls = new OwnershipControls { Rules = [new OwnershipControlsRule { ObjectOwnership = new ObjectOwnership(value) }] },
        });
    }

    /// <summary>
    /// <c>_grants(acl)</c>: an ACL's grants as sorted (grantee, permission) pairs, the owner named in
    /// the ACL's own <c>Owner</c> read as <c>"owner"</c>, another canonical user as <c>"other:&lt;id&gt;"</c>
    /// and a group as <c>"group:&lt;last segment of its URI&gt;"</c>.
    /// </summary>
    public static List<(string Who, string? Permission)> LabelledGrants(Owner? owner, IEnumerable<S3Grant>? grants)
    {
        var ownerId = owner?.Id;
        return [.. (grants ?? []).Select(g =>
        {
            var grantee = g.Grantee;
            var who = GranteeType(g) == "CanonicalUser"
                ? grantee.CanonicalUser == ownerId ? "owner" : "other:" + (grantee.CanonicalUser ?? "None")
                : "group:" + (grantee?.URI ?? string.Empty).Split('/')[^1];
            return (who, g.Permission?.Value);
        }).OrderBy(p => p.who, StringComparer.Ordinal).ThenBy(p => p.Value, StringComparer.Ordinal)];
    }

    /// <summary><c>_grants(s3.get_bucket_acl(Bucket=bucket))</c>.</summary>
    public static async Task<List<(string Who, string? Permission)>> LabelledBucketGrants(IAmazonS3 s3, string bucket)
    {
        ArgumentNullException.ThrowIfNull(s3);
        var acl = await s3.GetBucketAclAsync(new GetBucketAclRequest { BucketName = bucket });
        return LabelledGrants(acl.Owner, acl.Grants);
    }

    /// <summary>
    /// <c>s3.get_object_acl(Bucket=bucket, Key=key, VersionId=versionId)</c>; no version id addresses the
    /// current version.
    /// </summary>
    public static Task<GetObjectAclResponse> ObjectAcl(IAmazonS3 s3, string bucket, string key, string? versionId = null)
    {
        ArgumentNullException.ThrowIfNull(s3);
        return s3.GetObjectAclAsync(new GetObjectAclRequest { BucketName = bucket, Key = key, VersionId = versionId });
    }

    /// <summary><c>{(g["Grantee"].get("ID"), g["Permission"]) for g in acl["Grants"]}</c>.</summary>
    public static HashSet<(string? Id, string? Permission)> GrantPairs(IEnumerable<S3Grant>? grants) =>
        [.. (grants ?? []).Select(g => (g.Grantee?.CanonicalUser, g.Permission?.Value))];

    /// <summary>A Python set of tuples as <c>repr</c> shows it, its members sorted so messages are stable.</summary>
    public static string ReprSet(IEnumerable<(string? Id, string? Permission)> pairs)
    {
        var members = pairs.Order().Select(p => Py.Repr(p)).ToList();
        return members.Count == 0 ? "set()" : "{" + string.Join(", ", members) + "}";
    }

    /// <summary>
    /// <paramref name="count"/> grants to the canonical user <paramref name="ownerId"/>, cycling through
    /// <paramref name="permissions"/>, as the checks' <c>_grants(owner, n)</c> and <c>_policy(owner, n)</c> build them.
    /// </summary>
    public static List<S3Grant> OwnerGrants(string ownerId, int count, params string[] permissions)
    {
        ArgumentNullException.ThrowIfNull(permissions);
        return [.. Enumerable.Range(0, count).Select(i => UserGrant(ownerId, new S3Permission(permissions[i % permissions.Length])))];
    }

    /// <summary>
    /// <c>sorted((g["Grantee"]["Type"], g["Grantee"]["ID"], g["Permission"]) for g in grants)</c>: the
    /// grants as a sorted multiset.
    /// </summary>
    public static List<(string? Type, string? Id, string? Permission)> GrantTriples(IEnumerable<S3Grant>? grants) =>
        [.. (grants ?? []).Select(g => (Type: GranteeType(g) ?? "CanonicalUser", Id: g.Grantee?.CanonicalUser, Permission: g.Permission?.Value)).Order()];

    /// <summary><c>_tally(grants)</c> / <c>_by_permission(grants)</c>: how many grants carry each permission.</summary>
    public static Dictionary<string, int> CountByPermission(IEnumerable<S3Grant>? grants) =>
        (grants ?? []).GroupBy(g => g.Permission?.Value ?? "None", StringComparer.Ordinal)
            .OrderBy(g => g.Key, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.Count(), StringComparer.Ordinal);

    /// <summary>Python's <c>==</c> on two <see cref="CountByPermission"/> dictionaries.</summary>
    public static bool SameCounts(Dictionary<string, int> a, Dictionary<string, int> b)
    {
        ArgumentNullException.ThrowIfNull(a);
        ArgumentNullException.ThrowIfNull(b);
        return a.Count == b.Count && a.All(p => b.TryGetValue(p.Key, out var n) && n == p.Value);
    }

    /// <summary>
    /// The statement CDK's <c>enforceSSL: true</c> synthesises, against <paramref name="bucket"/>: deny
    /// every action over plain HTTP, on the bucket and its objects. <paramref name="sid"/> names the
    /// statement when the check gives it one.
    /// </summary>
    public static JsonObject EnforceSslPolicy(string bucket, string? sid = null, string partition = "aws")
    {
        var statement = new JsonObject();
        if (sid is not null)
        {
            statement["Sid"] = sid;
        }

        statement["Effect"] = "Deny";
        statement["Principal"] = new JsonObject { ["AWS"] = "*" };
        statement["Action"] = "s3:*";
        statement["Resource"] = new JsonArray($"arn:{partition}:s3:::{bucket}", $"arn:{partition}:s3:::{bucket}/*");
        statement["Condition"] = new JsonObject { ["Bool"] = new JsonObject { ["aws:SecureTransport"] = "false" } };
        return new JsonObject { ["Version"] = "2012-10-17", ["Statement"] = new JsonArray(statement) };
    }

    /// <summary>
    /// A policy document with <paramref name="extra"/> appended to <paramref name="policy"/>'s
    /// statements (<c>{**base, "Statement": base["Statement"] + [extra]}</c>); neither input changes.
    /// </summary>
    public static JsonObject WithStatement(JsonObject policy, JsonObject extra)
    {
        ArgumentNullException.ThrowIfNull(policy);
        var copy = (JsonObject)policy.DeepClone();
        ((JsonArray)copy["Statement"]!).Add(extra.DeepClone());
        return copy;
    }

    /// <summary>
    /// The estates' hardened bucket (<c>_carve_estate</c>, <c>_tenant_services_bucket</c>,
    /// <c>_make_bucket(hardened=True)</c>): versioned, encrypted by default with SSE-S3, every public
    /// access block on and, when <paramref name="policy"/> is given, carrying that bucket policy; emptied
    /// and deleted at cleanup. <paramref name="tag"/> tags it <c>{"sim2real": tag}</c> first.
    /// </summary>
    public static async Task<string> HardenedBucket(FidelityContext ctx, string prefix, Func<string, JsonObject>? policy = null, string? tag = null)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        var s3 = ctx.S3;
        var bucket = await CreateBucket(ctx, prefix);
        if (tag is not null)
        {
            await TagBucket(s3, bucket, tag);
        }

        await EnableVersioning(s3, bucket);
        await s3.PutBucketEncryptionAsync(new PutBucketEncryptionRequest
        {
            BucketName = bucket,
            ServerSideEncryptionConfiguration = new ServerSideEncryptionConfiguration
            {
                ServerSideEncryptionRules =
                [
                    new ServerSideEncryptionRule
                    {
                        ServerSideEncryptionByDefault = new ServerSideEncryptionByDefault { ServerSideEncryptionAlgorithm = ServerSideEncryptionMethod.AES256 },
                    },
                ],
            },
        });
        await s3.PutPublicAccessBlockAsync(new PutPublicAccessBlockRequest
        {
            BucketName = bucket,
            PublicAccessBlockConfiguration = Block(acls: true, ignoreAcls: true, policy: true, restrict: true),
        });
        if (policy is not null)
        {
            await s3.PutBucketPolicyAsync(new PutBucketPolicyRequest { BucketName = bucket, Policy = policy(bucket).ToJsonString() });
        }

        return bucket;
    }

    /// <summary><c>json.loads(s3.get_bucket_policy(Bucket=bucket)["Policy"])</c>.</summary>
    public static async Task<JsonNode?> StoredPolicy(IAmazonS3 s3, string bucket)
    {
        ArgumentNullException.ThrowIfNull(s3);
        return JsonNode.Parse((await s3.GetBucketPolicyAsync(new GetBucketPolicyRequest { BucketName = bucket })).Policy);
    }

    /// <summary><c>s3.get_bucket_policy_status(Bucket=bucket)["PolicyStatus"]["IsPublic"]</c>.</summary>
    public static async Task<bool?> PolicyIsPublic(IAmazonS3 s3, string bucket)
    {
        ArgumentNullException.ThrowIfNull(s3);
        return (await s3.GetBucketPolicyStatusAsync(new GetBucketPolicyStatusRequest { BucketName = bucket })).PolicyStatus?.IsPublic;
    }

    /// <summary>A JSON value as Python's <c>repr</c> of <c>json.loads</c> shows it, for messages.</summary>
    public static string ReprJson(JsonNode? node) => Py.Repr(node is null ? null : JsonSerializer.Deserialize<JsonElement>(node.ToJsonString()));

    /// <summary>
    /// <c>_open_uploads(s3, bucket, key)</c>: the UploadIds of the in-progress multipart uploads on
    /// exactly <paramref name="key"/>.
    /// </summary>
    public static async Task<List<string>> OpenUploadIdsOnKey(IAmazonS3 s3, string bucket, string key)
    {
        ArgumentNullException.ThrowIfNull(s3);
        var response = await s3.ListMultipartUploadsAsync(new ListMultipartUploadsRequest { BucketName = bucket, Prefix = key });
        return [.. (response.MultipartUploads ?? []).Where(u => u.Key == key).Select(u => u.UploadId)];
    }

    /// <summary>
    /// The unique id <c>iam:CreateRole</c> answers as <c>Role.RoleId</c> (<c>AROA</c> and 17 more
    /// characters), for a check that creates a role only to name its id in a policy: the role isn't created,
    /// and S3 never resolves the id.
    /// </summary>
    public static string RoleId()
    {
        const string alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZ234567";
        return "AROA" + new string([.. System.Security.Cryptography.RandomNumberGenerator.GetItems<char>(alphabet, 17)]);
    }

    /// <summary>
    /// A raw (path-style, unsigned) request for one subresource of an object, such as
    /// <c>GET /{bucket}/{key}?acl&amp;versionId=...</c>, answering the status, the error document's
    /// fields (none for a success) and the headers with lower-case names, as botocore reads all three.
    /// </summary>
    public static async Task<(int Status, Dictionary<string, string>? Error, Dictionary<string, string> Headers)> RawObjectSubresource(
        FidelityContext ctx, string method, string bucket, string key, string query)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        var http = ctx.RawHttpClient(AwsServiceType.S3);
        using var request = new HttpRequestMessage(new HttpMethod(method), new Uri($"{bucket}/{Uri.EscapeDataString(key)}?{query}", UriKind.Relative));
        using var response = await http.SendAsync(request, ctx.CancellationToken);
        var headers = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var header in response.Headers.Concat(response.Content.Headers))
        {
            headers[header.Key.ToLowerInvariant()] = string.Join(", ", header.Value);
        }

        var body = await response.Content.ReadAsByteArrayAsync(ctx.CancellationToken);
        return ((int)response.StatusCode, (int)response.StatusCode >= 300 ? XmlFields(body) : null, headers);
    }
}
