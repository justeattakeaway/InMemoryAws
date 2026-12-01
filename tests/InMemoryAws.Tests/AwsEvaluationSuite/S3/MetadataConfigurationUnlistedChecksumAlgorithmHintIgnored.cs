// Translated from behavioral/s3/check_metadata_configuration_unlisted_checksum_algorithm_hint_ignored.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Xml.Linq;
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.metadata-configuration-unlisted-checksum-algorithm-hint-ignored</summary>
/// <remarks>
/// The check's cleanup also deletes the journal table the configuration created in S3 Tables
/// (<c>s3tables:DeleteTable</c>); S3 Tables is not emulated, so the port leaves that cleanup out.
/// </remarks>
[Category("AwsEvaluationSuite")]
public sealed class MetadataConfigurationUnlistedChecksumAlgorithmHintIgnored
{
    private const string Header = "x-amz-sdk-checksum-algorithm";
    private const string CrcHeader = "x-amz-checksum-crc32";

    /// <summary>
    /// The body boto3 serializes for <c>MetadataConfiguration={"JournalTableConfiguration": {"RecordExpiration": {"Expiration": "DISABLED"}}}</c>.
    /// </summary>
    private static readonly byte[] Body = System.Text.Encoding.UTF8.GetBytes(
        "<MetadataConfiguration xmlns=\"http://s3.amazonaws.com/doc/2006-03-01/\"><JournalTableConfiguration><RecordExpiration>"
        + "<Expiration>DISABLED</Expiration></RecordExpiration></JournalTableConfiguration></MetadataConfiguration>");

    /// <summary>
    /// A metadata configuration request whose checksum algorithm hint names no documented algorithm,
    /// beside a valid CRC32 checksum, is accepted, while the same request with a CRC32 that does not
    /// match the body is refused: the checksum itself is what S3 verifies.
    /// </summary>
    [Test]
    [DisplayName("s3.metadata-configuration-unlisted-checksum-algorithm-hint-ignored")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-behav-s3mdh-");

        // The SDK refuses an unlisted algorithm before sending, so the hint is rewritten after the
        // CRC32 checksum is computed: here the request goes out raw, SigV4-signed, with the hint and
        // checksum boto3's event handlers leave on it. While corrupt is set the checksum is one that
        // does not match the body. What went out is kept as (hint, checksum, CRC32 of the body).
        var corrupt = true;
        var sent = new List<(string Hint, string Crc, string BodyCrc)>();
        ctx.OnCleanup(() => S3Fidelity.SafeDeleteMetadataConfiguration(s3, bucket));

        async Task<(int Status, string? Code, string? Message)> Create()
        {
            var bodyCrc = S3Fidelity.Crc32B64(Body);
            var crc = corrupt ? Convert.ToBase64String(BigEndian(S3Fidelity.Crc32(Body) ^ 1)) : bodyCrc;
            var headers = new Dictionary<string, string> { ["content-type"] = "application/xml", [Header] = "SHA3", [CrcHeader] = crc };
            sent.Add((headers[Header], headers[CrcHeader], bodyCrc));
            var host = $"s3.{ctx.Region}.amazonaws.com";
            var path = $"/{bucket}";
            var url = $"https://{host}{path}";
            var signed = S3Fidelity.SignHeaders(ctx.Region, "POST", host, path, Body, FidelityTime.UtcNow.UtcDateTime, headers, canonicalQuery: "metadataConfiguration=");
            var (status, _, response) = await S3Fidelity.Send(ctx, "POST", url + "?metadataConfiguration", signed, Body);
            if (status < 300 || response.Length == 0)
            {
                return (status, null, null);
            }

            var error = XElement.Parse(System.Text.Encoding.UTF8.GetString(response));
            return (status, error.Element("Code")?.Value, error.Element("Message")?.Value);
        }

        var (firstStatus, code, msg) = await Create();
        Ensure(firstStatus >= 300, "a CRC32 checksum that does not match the body was accepted");
        Ensure(sent.Count == 1, $"the mismatched request went out {sent.Count} times");
        var (hint, crc, bodyCrc) = sent[0];
        Ensure(hint == "SHA3", $"the checksum algorithm hint went out as {Py.Repr(hint)}");
        Ensure(!string.IsNullOrEmpty(crc) && crc != bodyCrc, $"the mismatched CRC32 went out as {Py.Repr(crc)}");
        Ensure(code == "BadDigest", $"a mismatched CRC32 beside the unlisted hint answered {Py.Repr(code)} ({Py.Repr(msg)})");
        Ensure(msg == "The CRC32 you specified did not match the calculated checksum.", $"a mismatched CRC32 beside the unlisted hint answered the message {Py.Repr(msg)}");
        var (readCode, readMsg) = await S3Fidelity.ErrorPair(
            () => s3.GetBucketMetadataConfigurationAsync(new GetBucketMetadataConfigurationRequest { BucketName = bucket }),
            "the refused request left a metadata configuration behind");
        Ensure(readCode == "MetadataConfigurationNotFound", $"reading the configuration after the refusal answered {Py.Repr(readCode)} ({Py.Repr(readMsg)})");
        Ensure(readMsg == "The metadata configuration was not found", $"reading the configuration after the refusal answered the message {Py.Repr(readMsg)}");

        corrupt = false;
        sent.Clear();
        var (acceptedStatus, acceptedCode, acceptedMessage) = await Create();
        Ensure(acceptedStatus < 300, $"the request with a matching CRC32 was refused: ({Py.Repr(acceptedCode)}, {Py.Repr(acceptedMessage)})");
        Ensure(sent.Count == 1, $"the accepted request went out {sent.Count} times");
        (hint, crc, bodyCrc) = sent[0];
        Ensure(hint == "SHA3", $"the checksum algorithm hint went out as {Py.Repr(hint)}");
        Ensure(crc == bodyCrc, $"the CRC32 went out as {Py.Repr(crc)}, the body's CRC32 is {Py.Repr(bodyCrc)}");

        var journal = await JournalSettled(s3, bucket, Math.Max(30.0, ctx.TimeLeftSeconds - 60));
        Ensure(journal.TableStatus == "ACTIVE", $"the journal table settled in {Py.Repr(journal.TableStatus)}");
        Ensure(journal.TableName == "journal", $"the journal table is named {Py.Repr(journal.TableName)}");
        Ensure(
            S3Fidelity.Repr(journal.RecordExpiration) == "{'Expiration': 'DISABLED'}",
            $"the journal record expiration read back as {S3Fidelity.Repr(journal.RecordExpiration)}");
    }

    private static byte[] BigEndian(uint value) => [(byte)(value >> 24), (byte)(value >> 16), (byte)(value >> 8), (byte)value];

    /// <summary><c>_journal(s3, bucket, budget_s)</c>: the journal table result once it leaves CREATING.</summary>
    private static async Task<JournalTableConfigurationResult> JournalSettled(IAmazonS3 s3, string bucket, double budgetS)
    {
        var elapsed = FidelityTime.StartNew();
        while (true)
        {
            var journal = (await S3Fidelity.MetadataResult(s3, bucket)).JournalTableConfigurationResult;
            if (journal.TableStatus != "CREATING" || elapsed.Elapsed.TotalSeconds > budgetS)
            {
                return journal;
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }
    }
}
