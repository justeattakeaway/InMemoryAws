// Translated from behavioral/s3/check_directory_bucket_name_outside_lowercase_digits_hyphens_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.directory-bucket-name-outside-lowercase-digits-hyphens-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class DirectoryBucketNameOutsideLowercaseDigitsHyphensRejected
{
    private const string Invalid = "The specified bucket is not valid.";

    /// <summary>Zone IDs that host S3 Express One Zone in us-west-2 (the guide's Endpoints table).</summary>
    private static readonly string[] ExpressZones = ["usw2-az1", "usw2-az3", "usw2-az4"];

    /// <summary>
    /// A directory bucket name holds only lowercase letters, digits and hyphens: an uppercase
    /// letter, an underscore or a period in the base name is refused, while the all-lowercase
    /// neighbour in the same zone is created and listed.
    /// </summary>
    [Test]
    [DisplayName("s3.directory-bucket-name-outside-lowercase-digits-hyphens-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ctl = ctx.S3Control;
        var (head, tail) = (FidelityContext.UniqueName("sim2real-dbn-"), FidelityContext.UniqueName("q"));

        var (name, zone) = await S3Fidelity.CreateDirectoryBucket(ctx, ctl, $"{head}-{tail}", ExpressZones, cleanup: false);
        ctx.OnCleanup(S3Fidelity.DeleteBucketTeardown(ctl, name));
        Ensure(await SettleListed(ctx, ctl, name, true), $"the valid directory bucket {Py.Repr(name)} is missing from ListDirectoryBuckets");

        var variants = new (string Why, string Bad)[]
        {
            ("an uppercase letter", $"{head}-{tail.ToUpperInvariant()}--{zone}--x-s3"),
            ("an underscore", $"{head}_{tail}--{zone}--x-s3"),
            ("a period", $"{head}.{tail}--{zone}--x-s3"),
        };
        foreach (var (why, bad) in variants)
        {
            // Sent raw: the .NET SDK refuses, before sending, a bucket name that isn't a valid host name.
            var (status, code, message) = await S3Fidelity.CreateDirectoryBucketOnTheWire(ctx, bad, zone);
            if (status < 300)
            {
                ctx.OnCleanup(S3Fidelity.DeleteBucketTeardown(ctl, bad));
                throw Fail($"CreateBucket accepted the directory bucket name {Py.Repr(bad)}");
            }

            Ensure(
                (code, message) == ("InvalidBucketName", Invalid),
                $"a base name with {why} gave {S3Fidelity.Repr((code, message))}, expected ('InvalidBucketName', {Py.Repr(Invalid)})");
            Ensure(!await Listed(ctl, bad), $"the refused name with {why} appears in ListDirectoryBuckets");
        }

        await ctl.DeleteBucketAsync(name);
        Ensure(!await SettleListed(ctx, ctl, name, false), $"the deleted directory bucket {Py.Repr(name)} is still listed");
    }

    private static async Task<bool> Listed(IAmazonS3 ctl, string name) => (await S3Fidelity.DirectoryBucketNames(ctl)).Contains(name);

    /// <summary><c>_settle_listed</c>: polls the listing until the name's presence equals <paramref name="want"/>.</summary>
    private static async Task<bool> SettleListed(FidelityContext ctx, IAmazonS3 ctl, string name, bool want)
    {
        var budget = Math.Max(10.0, Math.Min(60.0, ctx.TimeLeftSeconds - 30.0));
        var clock = FidelityTime.StartNew();
        while (true)
        {
            var seen = await Listed(ctl, name);
            if (seen == want || clock.Elapsed.TotalSeconds > budget)
            {
                return seen;
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }
    }
}
