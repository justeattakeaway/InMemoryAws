using InMemoryAws.S3.Model;

namespace InMemoryAws.S3;

/// <summary>S3 Select, which S3 closed to new accounts in July 2024: a caller that may read the object is told so.</summary>
internal sealed partial class InternalS3Client
{
    public override SelectObjectContentOutput SelectObjectContent(SelectObjectContentRequest request)
    {
        lock (Store.Gate)
        {
            GetBucket(request.Bucket);
            throw S3Errors.MethodNotAllowed("POST", "OBJECT");
        }
    }
}
