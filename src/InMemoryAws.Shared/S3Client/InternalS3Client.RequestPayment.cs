using InMemoryAws.S3.Model;

namespace InMemoryAws.S3;

/// <summary>Requester Pays: who pays for a bucket's requests (see <see cref="Authorize"/> for its enforcement).</summary>
internal sealed partial class InternalS3Client
{
    public override PutBucketRequestPaymentOutput PutBucketRequestPayment(PutBucketRequestPaymentRequest request)
    {
        var payer = request.RequestPaymentConfiguration?.Payer;
        if (payer is not ("Requester" or "BucketOwner"))
        {
            throw S3Errors.MalformedXml();
        }

        lock (Store.Gate)
        {
            GetBucket(request.Bucket).Payer = payer;
            return new PutBucketRequestPaymentOutput();
        }
    }

    public override GetBucketRequestPaymentOutput GetBucketRequestPayment(GetBucketRequestPaymentRequest request)
    {
        lock (Store.Gate)
        {
            return new GetBucketRequestPaymentOutput { Payer = GetBucket(request.Bucket).Payer };
        }
    }
}
