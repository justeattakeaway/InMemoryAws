namespace InMemoryAws.S3;

/// <summary>
/// The actions and condition keys a bucket policy may name in the <c>s3</c> namespace, as the
/// Service Authorization Reference lists them. PutBucketPolicy refuses a statement naming any other
/// (<c>MalformedPolicy</c>); names are matched without regard to case, as IAM matches them.
/// </summary>
internal static class S3PolicyVocabulary
{
    private static readonly HashSet<string> Actions = new(StringComparer.OrdinalIgnoreCase)
    {
        "AbortMultipartUpload", "AssociateAccessGrantsIdentityCenter", "BypassGovernanceRetention",
        "CreateAccessGrant", "CreateAccessGrantsInstance", "CreateAccessGrantsLocation", "CreateAccessPoint",
        "CreateAccessPointForObjectLambda", "CreateBucket", "CreateBucketMetadataConfiguration",
        "CreateBucketMetadataTableConfiguration", "CreateJob", "CreateMultiRegionAccessPoint", "CreateStorageLensGroup",
        "DeleteAccessGrant", "DeleteAccessGrantsInstance", "DeleteAccessGrantsInstanceResourcePolicy",
        "DeleteAccessGrantsLocation", "DeleteAccessPoint", "DeleteAccessPointForObjectLambda", "DeleteAccessPointPolicy",
        "DeleteAccessPointPolicyForObjectLambda", "DeleteBucket", "DeleteBucketMetadataConfiguration",
        "DeleteBucketMetadataTableConfiguration", "DeleteBucketOwnershipControls", "DeleteBucketPolicy",
        "DeleteBucketWebsite", "DeleteJobTagging", "DeleteMultiRegionAccessPoint", "DeleteObject",
        "DeleteObjectAnnotation", "DeleteObjectTagging", "DeleteObjectVersion", "DeleteObjectVersionAnnotation",
        "DeleteObjectVersionTagging", "DeleteStorageLensConfiguration", "DeleteStorageLensConfigurationTagging",
        "DeleteStorageLensGroup", "DescribeJob", "DescribeMultiRegionAccessPointOperation",
        "DissociateAccessGrantsIdentityCenter", "GetAccelerateConfiguration", "GetAccessGrant",
        "GetAccessGrantsInstance", "GetAccessGrantsInstanceForPrefix", "GetAccessGrantsInstanceResourcePolicy",
        "GetAccessGrantsLocation", "GetAccessPoint", "GetAccessPointConfigurationForObjectLambda",
        "GetAccessPointForObjectLambda", "GetAccessPointPolicy", "GetAccessPointPolicyForObjectLambda",
        "GetAccessPointPolicyStatus", "GetAccessPointPolicyStatusForObjectLambda", "GetAccountPublicAccessBlock",
        "GetAnalyticsConfiguration", "GetBucketAbac", "GetBucketAcl", "GetBucketCORS", "GetBucketLocation",
        "GetBucketLogging", "GetBucketMetadataConfiguration", "GetBucketMetadataTableConfiguration",
        "GetBucketNotification", "GetBucketObjectLockConfiguration", "GetBucketOwnershipControls", "GetBucketPolicy",
        "GetBucketPolicyStatus", "GetBucketPublicAccessBlock", "GetBucketRequestPayment", "GetBucketTagging",
        "GetBucketVersioning", "GetBucketWebsite", "GetDataAccess", "GetEncryptionConfiguration",
        "GetIntelligentTieringConfiguration", "GetInventoryConfiguration", "GetJobTagging",
        "GetLifecycleConfiguration", "GetMetricsConfiguration", "GetMultiRegionAccessPoint",
        "GetMultiRegionAccessPointPolicy", "GetMultiRegionAccessPointPolicyStatus", "GetMultiRegionAccessPointRoutes",
        "GetObject", "GetObjectAcl", "GetObjectAnnotation", "GetObjectAttributes", "GetObjectLegalHold",
        "GetObjectRetention", "GetObjectTagging", "GetObjectTorrent", "GetObjectVersion", "GetObjectVersionAcl",
        "GetObjectVersionAnnotation", "GetObjectVersionAttributes", "GetObjectVersionForReplication",
        "GetObjectVersionTagging", "GetObjectVersionTorrent", "GetReplicationConfiguration",
        "GetStorageLensConfiguration", "GetStorageLensConfigurationTagging", "GetStorageLensDashboard",
        "GetStorageLensGroup", "InitiateReplication", "ListAccessGrants", "ListAccessGrantsInstances",
        "ListAccessGrantsLocations", "ListAccessPoints", "ListAccessPointsForObjectLambda", "ListAllMyBuckets",
        "ListBucket", "ListBucketMultipartUploads", "ListBucketVersions", "ListCallerAccessGrants", "ListJobs",
        "ListMultiRegionAccessPoints", "ListMultipartUploadParts", "ListObjectAnnotations",
        "ListObjectVersionAnnotations", "ListStorageLensConfigurations", "ListStorageLensGroups",
        "ListTagsForResource", "ObjectOwnerOverrideToBucketOwner", "PauseReplication", "PutAccelerateConfiguration",
        "PutAccessGrantsInstanceResourcePolicy", "PutAccessPointConfigurationForObjectLambda", "PutAccessPointPolicy",
        "PutAccessPointPolicyForObjectLambda", "PutAccessPointPublicAccessBlock", "PutAccountPublicAccessBlock",
        "PutAnalyticsConfiguration", "PutBucketAbac", "PutBucketAcl", "PutBucketCORS", "PutBucketLogging",
        "PutBucketNotification", "PutBucketObjectLockConfiguration", "PutBucketOwnershipControls", "PutBucketPolicy",
        "PutBucketPublicAccessBlock", "PutBucketRequestPayment", "PutBucketTagging", "PutBucketVersioning",
        "PutBucketWebsite", "PutEncryptionConfiguration", "PutIntelligentTieringConfiguration",
        "PutInventoryConfiguration", "PutJobTagging", "PutLifecycleConfiguration", "PutMetricsConfiguration",
        "PutMultiRegionAccessPointPolicy", "PutObject", "PutObjectAcl", "PutObjectAnnotation", "PutObjectLegalHold",
        "PutObjectRetention", "PutObjectTagging", "PutObjectVersionAcl", "PutObjectVersionAnnotation",
        "PutObjectVersionTagging", "PutReplicationConfiguration", "PutStorageLensConfiguration",
        "PutStorageLensConfigurationTagging", "RenameObject", "ReplicateDelete", "ReplicateObject", "ReplicateTags",
        "RestoreObject", "SubmitMultiRegionAccessPointRoutes", "TagResource", "UntagResource",
        "UpdateAccessGrantsLocation", "UpdateBucketMetadataInventoryTableConfiguration",
        "UpdateBucketMetadataJournalTableConfiguration", "UpdateJobPriority", "UpdateJobStatus",
        "UpdateObjectEncryption", "UpdateStorageLensGroup",
    };

    private static readonly HashSet<string> ConditionKeys = new(StringComparer.OrdinalIgnoreCase)
    {
        "AccessGrantsInstanceArn", "AccessPointNetworkOrigin", "authType", "DataAccessPointAccount",
        "DataAccessPointArn", "delimiter", "ExistingJobOperation", "ExistingJobPriority", "if-match", "if-none-match",
        "InventoryAccessibleOptionalFields", "JobSuspendedCause", "LocationConstraint", "max-keys",
        "object-lock-legal-hold", "object-lock-mode", "object-lock-remaining-retention-days",
        "object-lock-retain-until-date", "ObjectCreationOperation", "prefix", "RequestJobOperation",
        "RequestJobPriority", "RequestObjectTagKeys", "ResourceAccount", "signatureAge", "signatureversion",
        "TlsVersion", "VersionId", "x-amz-acl", "x-amz-content-sha256", "x-amz-copy-source",
        "x-amz-grant-full-control", "x-amz-grant-read", "x-amz-grant-read-acp", "x-amz-grant-write",
        "x-amz-grant-write-acp", "x-amz-metadata-directive", "x-amz-object-ownership",
        "x-amz-server-side-encryption", "x-amz-server-side-encryption-aws-kms-key-id",
        "x-amz-server-side-encryption-customer-algorithm", "x-amz-storage-class",
        "x-amz-website-redirect-location",
    };

    /// <summary>The condition keys that name a tag after a slash (<c>s3:ExistingObjectTag/&lt;key&gt;</c>).</summary>
    private static readonly string[] TagKeyPrefixes =
    [
        "BucketTag/", "ExistingJobTag/", "ExistingObjectTag/", "RequestJobTag/", "RequestObjectTag/",
    ];

    /// <summary>
    /// Whether a statement's action is one a bucket policy may name: <c>*</c>, an <c>s3:</c> action S3
    /// defines, or an <c>s3:</c> pattern with a wildcard.
    /// </summary>
    public static bool IsValidAction(string action)
    {
        if (action == "*")
        {
            return true;
        }

        if (!action.StartsWith("s3:", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var name = action.Substring(3);
        return name.IndexOfAny(['*', '?']) >= 0 || Actions.Contains(name);
    }

    /// <summary>Whether a condition key is valid: any key outside the <c>s3:</c> namespace, or an <c>s3:</c> key S3 defines.</summary>
    public static bool IsValidConditionKey(string key)
    {
        if (!key.StartsWith("s3:", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        var name = key.Substring(3);
        return ConditionKeys.Contains(name)
            || TagKeyPrefixes.Any(p => name.Length > p.Length && name.StartsWith(p, StringComparison.OrdinalIgnoreCase));
    }
}
