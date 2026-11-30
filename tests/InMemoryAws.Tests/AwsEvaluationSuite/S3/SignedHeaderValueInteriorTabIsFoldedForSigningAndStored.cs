// Translated from behavioral/s3/check_signed_header_value_interior_tab_is_folded_for_signing_and_stored.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Text;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.signed-header-value-interior-tab-is-folded-for-signing-and-stored</summary>
[Category("AwsEvaluationSuite")]
public sealed class SignedHeaderValueInteriorTabIsFoldedForSigningAndStored
{
    private const string Check = "signed-header-value-interior-tab-is-folded-for-signing-and-stored";
    private const string SignatureMessage = "The request signature we calculated does not match the signature you provided. Check your key and signing method.";
    private const string Label = "alpha\tbeta";

    /// <summary>
    /// An interior TAB in a signed header value is folded to one space when S3 canonicalizes it:
    /// that PutObject is stored with the TAB kept, while a signature keeping the TAB is refused.
    /// </summary>
    [Test]
    [DisplayName("s3.signed-header-value-interior-tab-is-folded-for-signing-and-stored")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateTaggedBucket(ctx, "sim2real", Check, "sim2real-behav-hdr-");
        var extra = new Dictionary<string, string> { ["Content-Type"] = "text/plain", ["x-amz-meta-label"] = Label };
        var tabbed = "tabbed"u8.ToArray();

        var (status, body) = await S3SignedHeaderValues.SignedPut(ctx, bucket, "notes/kept.txt", tabbed, extra, S3SignedHeaderValues.Trimmed, Encoding.UTF8);
        Ensure(status == 403, $"a signature keeping the TAB answered {status}: {S3Fidelity.Head(body, 400)}");
        var got = S3SignedHeaderValues.ErrorXml(body);
        Ensure(got == ("SignatureDoesNotMatch", SignatureMessage), $"refusal was {S3Fidelity.Repr(got)}");
        got = await S3Fidelity.ClientError(() => S3Fidelity.HeadObject(s3, bucket, "notes/kept.txt"), "expected the call to be refused, but it succeeded");
        Ensure(got == ("404", "Not Found"), $"the refused PutObject left an object: HeadObject {S3Fidelity.Repr(got)}");

        (status, body) = await S3SignedHeaderValues.SignedPut(ctx, bucket, "notes/folded.txt", tabbed, extra, S3SignedHeaderValues.Folded, Encoding.UTF8);
        Ensure(status == 200, $"the PutObject with the TAB folded answered {status}: {S3Fidelity.Head(body, 400)}");
        var head = await S3Fidelity.HeadObject(s3, bucket, "notes/folded.txt");
        var headMeta = head.Metadata.Keys.ToDictionary(k => k.Replace("x-amz-meta-", string.Empty, StringComparison.Ordinal), k => head.Metadata[k]);
        Ensure(Py.Equal(headMeta, new Dictionary<string, string> { ["label"] = Label }), $"HeadObject metadata was {Py.Repr(headMeta)}");
        using var obj = await s3.GetObjectAsync(bucket, "notes/folded.txt");
        var objMeta = obj.Metadata.Keys.ToDictionary(k => k.Replace("x-amz-meta-", string.Empty, StringComparison.Ordinal), k => obj.Metadata[k]);
        var data = await S3Fidelity.ReadBody(obj);
        Ensure(
            Py.Equal(objMeta, new Dictionary<string, string> { ["label"] = Label }) && data.AsSpan().SequenceEqual(tabbed),
            $"GetObject returned {Py.Repr((objMeta, data))}");
    }
}
