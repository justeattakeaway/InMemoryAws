// Translated from behavioral/s3/check_replication_owner_override_without_destination_account_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Security;
using System.Xml.Linq;
using Amazon.S3;
using Amazon.S3.Model;
using InMemoryAws.Http;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.replication-owner-override-without-destination-account-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class ReplicationOwnerOverrideWithoutDestinationAccountRejected
{
    private const string Check = "replication-owner-override-without-destination-account-rejected";
    private static readonly (string?, string?) NoAccount =
        ("InvalidRequest", "Account must be specified if the Owner in AccessControlTranslation has a value");
    private static readonly (string?, string?, string?) EmptyAccount =
        ("InvalidArgument", "Account must contain a valid AccountId", "Account");
    private static readonly (string?, string?, string?) ForeignOwner =
        ("InvalidArgument", "The destination bucket owner is different from the one specified in Account", "Account");
    private static readonly (string?, string?) NotConfigured =
        ("ReplicationConfigurationNotFoundError", "The replication configuration was not found");

    /// <summary>
    /// A replication rule asking S3 to hand replicas to the destination owner is refused unless
    /// its destination names that owner's account, and every refusal leaves the stored rules as they were.
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/userguide/replication-change-owner.html
    /// </summary>
    [Test]
    [DisplayName("s3.replication-owner-override-without-destination-account-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;

        // The check creates an IAM role (and its inline policy) only to name it here; the cloud checks no role it doesn't have.
        var roleArn = ctx.RoleArn(FidelityContext.UniqueName("sim2real-ownover-role-"));

        var source = await MakeBucket(ctx, s3, "sim2real-ownover-src-");
        var target = await MakeBucket(ctx, s3, "sim2real-ownover-dst-");
        ctx.OnCleanup(() => Gone(() => s3.DeleteBucketReplicationAsync(new DeleteBucketReplicationRequest { BucketName = source }), "NoSuchBucket"));

        // The error document's ArgumentName is dropped by the .NET SDK, so the refused puts are sent
        // over raw HTTP, with the configuration boto3 would serialize, and every member read back.
        Task<Dictionary<string, string>> Refused(string ruleId, string? account, bool overrideOwner) =>
            RefusedPut(ctx, source, Configuration(roleArn, target, ruleId, account, overrideOwner));
        async Task<ReplicationRule> Stored() =>
            (await s3.GetBucketReplicationAsync(new GetBucketReplicationRequest { BucketName = source })).Configuration.Rules[0];
        Task Put(string ruleId, string? account, bool overrideOwner) =>
            S3Fidelity.PutReplication(s3, source, roleArn, Rule(target, ruleId, account, overrideOwner));

        var missing = await Refused("invoices-to-archive", null, overrideOwner: true);
        var got = (missing.GetValueOrDefault("Code"), missing.GetValueOrDefault("Message"));
        Ensure(got == NoAccount, $"owner override with no Account: expected {S3Fidelity.Repr(NoAccount)}, got {S3Fidelity.Repr(got)}");

        var empty = await Refused("invoices-to-archive", "", overrideOwner: true);
        var got3 = (empty.GetValueOrDefault("Code"), empty.GetValueOrDefault("Message"), empty.GetValueOrDefault("ArgumentName"));
        Ensure(got3 == EmptyAccount, $"owner override with an empty Account: expected {Repr(EmptyAccount)}, got {Repr(got3)}");

        var other = await Refused("invoices-to-archive", "not-an-account", overrideOwner: true);
        got3 = (other.GetValueOrDefault("Code"), other.GetValueOrDefault("Message"), other.GetValueOrDefault("ArgumentName"));
        Ensure(got3 == ForeignOwner, $"Account naming no bucket owner: expected {Repr(ForeignOwner)}, got {Repr(got3)}");

        // The .NET SDK answers GetBucketReplication's 404 as an empty success; the refusal is read off the wire.
        var nothing = await S3Fidelity.RawError(ctx, "GET", $"{source}?replication");
        got = (nothing.Code, nothing.Message);
        Ensure(
            got == NotConfigured,
            $"after three refusals the bucket must hold no rules: expected {S3Fidelity.Repr(NotConfigured)}, got {S3Fidelity.Repr(got)}");

        // The legal neighbour: the same override with the destination owner's account is stored.
        await Put("invoices-to-archive", ctx.Account, overrideOwner: true);
        var first = await Stored();
        var dest = first.Destination;
        Ensure(first.Id == "invoices-to-archive", $"stored rule id {Py.Repr(first.Id)}, expected 'invoices-to-archive'");
        Ensure(
            dest.AccessControlTranslation?.Owner?.Value == "Destination",
            $"stored override {Py.Repr(dest.AccessControlTranslation?.Owner?.Value)}, expected {{'Owner': 'Destination'}}");
        Ensure(dest.AccountId == ctx.Account, "stored destination Account is not the caller's account");

        var again = await Refused("invoices-to-archive-v2", null, overrideOwner: true);
        got = (again.GetValueOrDefault("Code"), again.GetValueOrDefault("Message"));
        Ensure(got == NoAccount, $"refused replacement: expected {S3Fidelity.Repr(NoAccount)}, got {S3Fidelity.Repr(got)}");
        var kept = await Stored();
        Ensure(Describe(kept) == Describe(first), $"a refused replacement changed the stored rule to {Describe(kept)}");

        // Account alone, without the override, is accepted and the override is dropped.
        await Put("invoices-to-archive-v3", ctx.Account, overrideOwner: false);
        var last = await Stored();
        Ensure(last.Id == "invoices-to-archive-v3", $"stored rule id {Py.Repr(last.Id)}, expected 'invoices-to-archive-v3'");
        Ensure(
            last.Destination.AccessControlTranslation is null,
            $"override still stored after it was removed: {Describe(last)}");
        Ensure(last.Destination.AccountId == ctx.Account, "Account was not kept on the rule without the override");
    }

    private static string Repr((string?, string?, string?) triple) =>
        $"({Py.Repr(triple.Item1)}, {Py.Repr(triple.Item2)}, {Py.Repr(triple.Item3)})";

    /// <summary>The rule's members, for comparing a stored rule as a whole.</summary>
    private static string Describe(ReplicationRule rule) =>
        $"{{'ID': {Py.Repr(rule.Id)}, 'Priority': {rule.Priority}, 'Status': {Py.Repr(rule.Status?.Value)}, " +
        $"'Filter': {{'Prefix': {Py.Repr(rule.Filter?.Prefix)}}}, " +
        $"'DeleteMarkerReplication': {{'Status': {Py.Repr(rule.DeleteMarkerReplication?.Status?.Value)}}}, " +
        $"'Destination': {{'Bucket': {Py.Repr(rule.Destination?.BucketArn)}, 'Account': {Py.Repr(rule.Destination?.AccountId)}, " +
        $"'AccessControlTranslation': {Py.Repr(rule.Destination?.AccessControlTranslation?.Owner?.Value)}}}}}";

    private static ReplicationRule Rule(string target, string ruleId, string? account, bool overrideOwner) => new()
    {
        Id = ruleId,
        Priority = 2,
        Status = ReplicationRuleStatus.Enabled,
        Filter = new ReplicationRuleFilter { Prefix = "invoices/" },
        DeleteMarkerReplication = new DeleteMarkerReplication { Status = DeleteMarkerReplicationStatus.Disabled },
        Destination = new ReplicationDestination
        {
            BucketArn = $"arn:aws:s3:::{target}",
            AccountId = account,
            AccessControlTranslation = overrideOwner ? new AccessControlTranslation { Owner = OwnerOverride.Destination } : null,
        },
    };

    /// <summary><c>_config(role_arn, target, rule_id, extra)</c> as the XML boto3 sends.</summary>
    private static string Configuration(string roleArn, string target, string ruleId, string? account, bool overrideOwner) =>
        "<ReplicationConfiguration xmlns=\"http://s3.amazonaws.com/doc/2006-03-01/\">" +
        $"<Role>{SecurityElement.Escape(roleArn)}</Role>" +
        $"<Rule><ID>{SecurityElement.Escape(ruleId)}</ID><Priority>2</Priority><Status>Enabled</Status>" +
        "<Filter><Prefix>invoices/</Prefix></Filter>" +
        "<DeleteMarkerReplication><Status>Disabled</Status></DeleteMarkerReplication>" +
        $"<Destination><Bucket>arn:aws:s3:::{target}</Bucket>" +
        (account is null ? "" : $"<Account>{SecurityElement.Escape(account)}</Account>") +
        (overrideOwner ? "<AccessControlTranslation><Owner>Destination</Owner></AccessControlTranslation>" : "") +
        "</Destination></Rule></ReplicationConfiguration>";

    /// <summary>
    /// <c>_refused(call)</c> over raw HTTP: PutBucketReplication with <paramref name="xml"/>, and the
    /// error document's members (botocore's <c>exc.response["Error"]</c>); an accepted call fails the check.
    /// </summary>
    private static async Task<Dictionary<string, string>> RefusedPut(FidelityContext ctx, string bucket, string xml)
    {
        using var content = new StringContent(xml, System.Text.Encoding.UTF8, "application/xml");
        using var response = await ctx.RawHttpClient(AwsServiceType.S3).PutAsync(new Uri(bucket + "?replication", UriKind.Relative), content);
        if (response.IsSuccessStatusCode)
        {
            throw Fail("the request was expected to be refused, but it was accepted");
        }

        var document = XDocument.Parse(await response.Content.ReadAsStringAsync());
        return document.Root!.Elements().ToDictionary(e => e.Name.LocalName, e => e.Value, StringComparer.Ordinal);
    }

    private static async Task<string> MakeBucket(FidelityContext ctx, IAmazonS3 s3, string prefix)
    {
        var name = await S3Fidelity.CreateBucket(ctx, prefix);
        await s3.PutBucketTaggingAsync(new PutBucketTaggingRequest { BucketName = name, TagSet = [new Tag { Key = "sim2real", Value = Check }] });
        await S3Fidelity.PutVersioning(s3, name, "Enabled");
        return name;
    }

    private static async Task Gone(Func<Task> call, params string[] codes)
    {
        try
        {
            await call();
        }
        catch (AmazonS3Exception ex) when (codes.Contains(ex.ErrorCode))
        {
        }
    }
}
