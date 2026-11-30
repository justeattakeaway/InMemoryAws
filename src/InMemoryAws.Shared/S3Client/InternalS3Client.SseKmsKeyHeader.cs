namespace InMemoryAws.S3;

/// <summary>The KMS key id header of a write.</summary>
internal sealed partial class InternalS3Client
{
    /// <summary>
    /// A KMS key id (<c>x-amz-server-side-encryption-aws-kms-key-id</c>) selects a key only beside
    /// <c>aws:kms</c> or <c>aws:kms:dsse</c>: named beside another algorithm (or none), the write is
    /// refused as <c>InvalidArgument</c>.
    /// </summary>
    private static void CheckSseKmsKeyHeader(string? serverSideEncryption, string? kmsKeyId)
    {
        if (kmsKeyId is not null && serverSideEncryption is not ("aws:kms" or "aws:kms:dsse"))
        {
            throw S3Errors.InvalidArgument(
                "Server Side Encryption with AWS KMS managed key requires HTTP header x-amz-server-side-encryption : aws:kms",
                "x-amz-server-side-encryption",
                serverSideEncryption ?? "null");
        }
    }
}
