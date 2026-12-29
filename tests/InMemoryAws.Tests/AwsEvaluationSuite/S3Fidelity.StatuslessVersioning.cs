using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite;

/// <summary>
/// What the ports about a versioning configuration with no Status share: that configuration as boto3
/// sends it, the stored state as boto3 reads it, and the checks' polls of a key's versions.
/// </summary>
public static class S3StatuslessVersioning
{
    /// <summary>
    /// <c>s3.put_bucket_versioning(Bucket=bucket, VersioningConfiguration={"MFADelete": mfaDelete})</c> (an
    /// empty configuration when null), sent raw and signed with the CRC32 botocore adds: the .NET SDK's
    /// model has a default Status. Returns the refusal; an accepted call fails the check.
    /// </summary>
    public static async Task<(string? Code, int Status, string? Message)> Refusal(FidelityContext ctx, string bucket, string? mfaDelete, string whenAccepted)
    {
        const string root = "<VersioningConfiguration xmlns=\"http://s3.amazonaws.com/doc/2006-03-01/\"";
        var body = Encoding.UTF8.GetBytes(mfaDelete is null ? root + " />" : $"{root}><MfaDelete>{mfaDelete}</MfaDelete></VersioningConfiguration>");
        var headers = new Dictionary<string, string>
        {
            ["content-type"] = "application/xml",
            ["x-amz-sdk-checksum-algorithm"] = "CRC32",
            ["x-amz-checksum-crc32"] = S3Fidelity.Crc32B64(body),
        };
        var (status, code, message) = await S3Fidelity.SignedRaw(ctx, "PUT", bucket, null, [("versioning", string.Empty)], headers, body);
        Ensure(status >= 300, whenAccepted);
        return (code, status, message);
    }

    /// <summary>
    /// <c>state.get("Status"), state.get("MFADelete")</c> of <c>s3.get_bucket_versioning(Bucket=bucket)</c>, read
    /// off the wire: the .NET SDK reports an absent Status as <c>Off</c>.
    /// </summary>
    public static async Task<(string? Status, string? MfaDelete)> State(FidelityContext ctx, string bucket)
    {
        var root = XElement.Parse(await S3CoreFidelity.RawBucketSubresource(ctx, bucket, "versioning"));
        Ensure(root.Name.LocalName == "VersioningConfiguration", $"GetBucketVersioning answered {root}");
        string? Member(string name) => root.Elements().FirstOrDefault(e => e.Name.LocalName == name)?.Value;
        return (Member("Status"), Member("MfaDelete"));
    }

    /// <summary>
    /// Polls ListObjectVersions until <paramref name="settled"/> holds of the version ids of exactly
    /// <paramref name="key"/> (no delete markers), and returns them.
    /// </summary>
    public static async Task<List<string>> VersionsUntil(
        FidelityContext ctx, IAmazonS3 s3, string bucket, string key, Func<List<string>, bool> settled, Func<string, string> whenTimedOut)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        ArgumentNullException.ThrowIfNull(settled);
        ArgumentNullException.ThrowIfNull(whenTimedOut);
        var budget = Math.Max(5.0, Math.Min(60.0, ctx.TimeLeftSeconds - 30.0));
        var clock = FidelityTime.StartNew();
        while (true)
        {
            var ids = (await S3ObjVerEstate.AllVersions(s3, bucket, key)).Versions.Where(v => v.Key == key).Select(v => v.VersionId).ToList();
            if (settled(ids))
            {
                return ids;
            }

            Ensure(clock.Elapsed.TotalSeconds <= budget, whenTimedOut(Py.Repr(ids)));
            await FidelityTime.Delay(TimeSpan.FromSeconds(1.0));
        }
    }

    /// <summary>
    /// PutObject until it returns a minted VersionId while newly enabled versioning propagates: that id, and
    /// whether an earlier write stored the null version.
    /// </summary>
    public static async Task<(string VersionId, bool WroteNull)> PutUntilMinted(FidelityContext ctx, IAmazonS3 s3, string bucket, string key, string body)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        ArgumentNullException.ThrowIfNull(s3);
        var budget = Math.Max(5.0, Math.Min(300.0, ctx.TimeLeftSeconds - 60.0));
        var clock = FidelityTime.StartNew();
        var wroteNull = false;
        while (true)
        {
            var minted = (await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = key, ContentBody = body })).VersionId;
            if (minted is not null and not "null")
            {
                Ensure(
                    Regex.IsMatch(minted, @"\A[!-~]{1,1024}\z"),
                    $"PutObject returned VersionId {Py.Repr(minted)}, not a URL-ready token of 1-1024 chars");
                return (minted, wroteNull);
            }

            wroteNull = true;
            Ensure(clock.Elapsed.TotalSeconds <= budget, $"PutObject on the enabled bucket kept returning VersionId {Py.Repr(minted)}");
            await FidelityTime.Delay(TimeSpan.FromSeconds(2.0));
        }
    }
}
