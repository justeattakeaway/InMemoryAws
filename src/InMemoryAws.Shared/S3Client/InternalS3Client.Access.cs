using InMemoryAws.Iam;

namespace InMemoryAws.S3;

/// <summary>
/// What callers the cloud's IAM knows may do: their own policies, and the policy of the bucket they act on.
/// </summary>
internal sealed partial class InternalS3Client
{
    /// <summary>What the request's caller may do; <see langword="null"/> when it is the account's root user (unless the cloud tracks usage), or made no HTTP request.</summary>
    internal CallerAccess? Access { get; set; }

    /// <summary>The object tags a request carries in its body, for operations that send them there.</summary>
    private List<Model.Tag>? _bodyTags;

    /// <summary>
    /// The actions a directory bucket's data takes a session for: made without one, they need
    /// <c>s3express:CreateSession</c> on the bucket instead of an action of their own.
    /// </summary>
    private static bool IsZonalAction(string action) =>
        action is "ListBucket" or "ListBucketMultipartUploads" or "CreateSession" or "RenameObject" || ObjectActions.ContainsValue(action);

    /// <summary>
    /// Authorizes an operation on a bucket: its action, then the others it needs for what the request asks
    /// besides (an object's tags, ACL or lock).
    /// </summary>
    private void Require(S3Bucket bucket, string operation, string action, string resource, Http.S3WireRequest request)
    {
        // These are authorized on each object they name, which only their body tells.
        if (operation is "DeleteObjects" or "PostObject" && !bucket.IsDirectory)
        {
            return;
        }

        if (request.Key is { } key && resource == bucket.Arn)
        {
            resource = $"{bucket.Arn}/{key}";
        }

        Require(bucket, action, resource);
        if (operation == "GetObjectAttributes")
        {
            var ofVersion = request.Query("versionId") is not null;
            Require(bucket, ofVersion ? "GetObjectVersion" : "GetObject", resource);
            if (ofVersion)
            {
                Require(bucket, "GetObjectVersionAttributes", resource);
            }
        }

        if (operation is not ("PutObject" or "CopyObject" or "CreateMultipartUpload") || bucket.IsDirectory)
        {
            return;
        }

        if (!string.IsNullOrEmpty(request.Header("x-amz-tagging")))
        {
            Require(bucket, "PutObjectTagging", resource);
        }

        if (AclHeaders.Any(header => request.Header(header) is not null))
        {
            Require(bucket, "PutObjectAcl", resource);
        }

        if (request.Header("x-amz-object-lock-mode") is not null || request.Header("x-amz-object-lock-retain-until-date") is not null)
        {
            Require(bucket, "PutObjectRetention", resource);
        }

        if (request.Header("x-amz-object-lock-legal-hold") is not null)
        {
            Require(bucket, "PutObjectLegalHold", resource);
        }
    }

    /// <summary>
    /// Refuses the request with <c>AccessDenied</c> unless the policies of a caller the cloud's IAM knows, and
    /// the bucket's, if any, let it do <paramref name="action"/>.
    /// </summary>
    private void Require(S3Bucket bucket, string action, string resource, Model.ObjectIdentifier? deleteEntry = null)
    {
        if (Refusal(bucket, action, resource, deleteEntry) is { } refusal)
        {
            throw S3Errors.AccessDenied(refusal);
        }
    }

    /// <summary>S3's refusal of <paramref name="action"/> to a caller the cloud's IAM knows; <see langword="null"/> when it may.</summary>
    private string? Refusal(S3Bucket bucket, string action, string resource, Model.ObjectIdentifier? deleteEntry = null)
    {
        if (!bucket.IsDirectory)
        {
            return Refusal("s3:" + action, resource, bucket, action, deleteEntry);
        }

        var arn = bucket.DirectoryArn(_cloud.CurrentAccountId);
        return Refusal("s3express:" + (IsZonalAction(action) ? "CreateSession" : action), arn, bucket, action, deleteEntry);
    }

    /// <summary>Refuses an operation that acts on no bucket there is: listing them, or creating one.</summary>
    private void RequireOnAccount(string name, string resource, Action<IamRequestContext>? describe = null)
    {
        if (Refusal(name, resource, null, name, null, describe) is { } refusal)
        {
            throw S3Errors.AccessDenied(refusal);
        }
    }

    private string? Refusal(
        string name,
        string resource,
        S3Bucket? bucket,
        string action,
        Model.ObjectIdentifier? deleteEntry,
        Action<IamRequestContext>? describe = null)
    {
        if (Access is not { } access)
        {
            return null;
        }

        var facts = PolicyRequest(action, resource, deleteEntry);
        var version = Addressed(bucket, resource, deleteEntry);
        var refusal = access.Refusal(name, resource, bucket?.Policy, context =>
        {
            context.ExceptsWithoutAccount = true;
            foreach (var key in facts.ServiceKeys ?? new Dictionary<string, string?>())
            {
                context.Set(key.Key, key.Value);
            }

            foreach (var key in facts.MultiValuedKeys ?? new Dictionary<string, IReadOnlyList<string>>())
            {
                context.Set(key.Key, key.Value);
            }

            foreach (var header in ConditionHeaders)
            {
                context.Set("s3:" + (header.StartsWith("x-amz-object-lock", StringComparison.Ordinal) ? header["x-amz-".Length..] : header), Request?.Header(header));
            }

            context.Set("aws:ResourceAccount", _cloud.CurrentAccountId);
            foreach (var tag in _bodyTags ?? [])
            {
                context.Set("s3:RequestObjectTag/" + tag.Key, tag.Value);
            }

            context.Set("s3:RequestObjectTagKeys", (_bodyTags ?? []).Select(tag => tag.Key!));
            foreach (var tag in version?.Tags ?? [])
            {
                context.Set("s3:ExistingObjectTag/" + tag.Key, tag.Value);
            }

            if (bucket is { AbacStatus: "Enabled", Tags: { } tags })
            {
                context.SetResourceTags(tags.Select(tag => new KeyValuePair<string, string>(tag.Key ?? "", tag.Value ?? "")));
                foreach (var tag in tags)
                {
                    context.Set("s3:BucketTag/" + tag.Key, tag.Value);
                }
            }

            describe?.Invoke(context);
        });
        return refusal is null ? null
            // The one refusal that names no resource.
            : name == "s3:ListAllMyBuckets" ? $"User: {access.Caller.Arn} is not authorized to perform: {name} {refusal}"
            : access.Denied(name, $"\"{resource}\"", refusal);
    }

    /// <summary>The object version an action is on, whose tags a policy may test.</summary>
    private S3ObjectVersion? Addressed(S3Bucket? bucket, string resource, Model.ObjectIdentifier? deleteEntry)
    {
        if (bucket is null || resource.Length <= bucket.Arn.Length + 1 || !resource.StartsWith(bucket.Arn + "/", StringComparison.Ordinal))
        {
            return null;
        }

        var key = resource[(bucket.Arn.Length + 1)..];
        var versionId = deleteEntry is null ? Request?.Query("versionId") : deleteEntry.VersionId;
        return versionId is null ? bucket.Current(key) : bucket.Version(key, versionId);
    }

    /// <summary>CreateBucket, with the actions its ACL, ownership and Object Lock need of a caller besides.</summary>
    private void RequireCreate(string name, Model.CreateBucketRequest request)
    {
        if (Access is null)
        {
            return;
        }

        var arn = "arn:aws:s3:::" + name;
        RequireOnAccount("s3:CreateBucket", arn, context => context
            .Set("s3:LocationConstraint", request.CreateBucketConfiguration?.LocationConstraint)
            .SetRequestTags((request.CreateBucketConfiguration?.Tags ?? []).Select(tag => new KeyValuePair<string, string>(tag.Key ?? "", tag.Value ?? ""))));
        if (AclHeaders.Any(header => Request?.Header(header) is not null))
        {
            RequireOnAccount("s3:PutBucketAcl", arn);
        }

        if (request.ObjectOwnership is not null)
        {
            RequireOnAccount("s3:PutBucketOwnershipControls", arn);
        }

        if (request.ObjectLockEnabledForBucket == true)
        {
            RequireOnAccount("s3:PutBucketVersioning", arn);
            RequireOnAccount("s3:PutBucketObjectLockConfiguration", arn);
        }
    }

    private static readonly string[] AclHeaders =
    [
        "x-amz-acl",
        "x-amz-grant-read",
        "x-amz-grant-write",
        "x-amz-grant-read-acp",
        "x-amz-grant-write-acp",
        "x-amz-grant-full-control",
    ];

    /// <summary>Headers that are condition keys of the same name, beyond those every policy evaluation has.</summary>
    private static readonly string[] ConditionHeaders =
    [
        "x-amz-grant-read",
        "x-amz-grant-write",
        "x-amz-grant-read-acp",
        "x-amz-grant-write-acp",
        "x-amz-grant-full-control",
        "x-amz-website-redirect-location",
        "x-amz-object-lock-mode",
        "x-amz-object-lock-retain-until-date",
        "x-amz-object-lock-legal-hold",
        "x-amz-bucket-namespace",
    ];
}
