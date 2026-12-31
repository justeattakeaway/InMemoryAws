// Translated from behavioral/iam/check_get_aws_managed_policy_metadata_and_default_version.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.IdentityManagement.Model;
using Amazon.SecurityToken.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.get-aws-managed-policy-metadata-and-default-version</summary>
[Category("AwsEvaluationSuite")]
public sealed class GetAwsManagedPolicyMetadataAndDefaultVersion
{
    private static readonly (string, string) PolicyNames = ("ReadOnlyAccess", "AmazonDynamoDBReadOnlyAccess");
    private const string AbsentPolicyName = "Sim2realNoSuchManagedPolicy";

    /// <summary>
    /// GetPolicy on AWS managed policies returns their name, ARN, path and default version. The default
    /// version is vN with a 2012-10-17 document; an absent AWS-owned name is NoSuchEntity.
    /// </summary>
    [Test]
    [DisplayName("iam.get-aws-managed-policy-metadata-and-default-version")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var partition = await Partition(ctx);

        foreach (var name in new[] { PolicyNames.Item1, PolicyNames.Item2 })
        {
            var arn = $"arn:{partition}:iam::aws:policy/{name}";
            var policy = (await iam.GetPolicyAsync(new GetPolicyRequest { PolicyArn = arn })).Policy;
            Ensure(policy.PolicyName == name, $"GetPolicy({Py.Repr(arn)}) PolicyName {Py.Repr(policy.PolicyName)}");
            Ensure(policy.Arn == arn, $"GetPolicy({Py.Repr(arn)}) answered for {Py.Repr(policy.Arn)}");
            Ensure(policy.Path == "/", $"GetPolicy({Py.Repr(arn)}) Path {Py.Repr(policy.Path)}");
            Ensure(policy.IsAttachable!.Value == true, $"GetPolicy({Py.Repr(arn)}) IsAttachable {Py.Repr(policy.IsAttachable)}");
            Ensure(Py.FullMatch(@"ANPA[A-Z0-9]{17}", policy.PolicyId).Success, $"GetPolicy({Py.Repr(arn)}) PolicyId {Py.Repr(policy.PolicyId)}");
            var defaultVersion = policy.DefaultVersionId;
            Ensure(Py.FullMatch(@"v[1-9][0-9]*", defaultVersion).Success, $"GetPolicy({Py.Repr(arn)}) DefaultVersionId {Py.Repr(defaultVersion)}");

            var version = (await iam.GetPolicyVersionAsync(new GetPolicyVersionRequest { PolicyArn = arn, VersionId = defaultVersion })).PolicyVersion;
            Ensure(version.VersionId == defaultVersion, $"GetPolicyVersion({Py.Repr(arn)}) answered version {Py.Repr(version.VersionId)}");
            Ensure(version.IsDefaultVersion!.Value == true, $"GetPolicyVersion({Py.Repr(arn)}) IsDefaultVersion {Py.Repr(version.IsDefaultVersion)}");
            JsonNode? document = Document(version.Document);
            Ensure(
                Py.Equal(document!["Version"], "2012-10-17"),
                $"default version of {Py.Repr(arn)} has policy language version {Py.Repr(document!["Version"])}");
            JsonNode? statements = document!["Statement"];
            Ensure(statements is JsonArray && Truthy(statements), $"default version of {Py.Repr(arn)} has no statements: {Py.Repr(statements)}");
        }

        var absentArn = $"arn:{partition}:iam::aws:policy/{AbsentPolicyName}";
        var (code, message) = await Error(() => iam.GetPolicyAsync(new GetPolicyRequest { PolicyArn = absentArn }));
        Ensure(
            (code, message) == ("NoSuchEntity", $"Policy {absentArn} was not found."),
            $"GetPolicy({Py.Repr(absentArn)}) gave {Py.Repr((code, message))}");
    }

    /// <summary>
    /// The caller's partition, taken from its own ARN.
    /// </summary>
    private static async Task<string> Partition(FidelityContext ctx)
    {
        var arn = (await ctx.Sts.GetCallerIdentityAsync(new GetCallerIdentityRequest())).Arn;
        var parts = arn.Split(":").ToList();
        Ensure(
            parts.Count > 2 && parts[0] == "arn" && !string.IsNullOrEmpty(parts[1]),
            $"GetCallerIdentity returned Arn {Py.Repr(arn)}, from which no partition can be read");
        return parts[1];
    }

    /// <summary>
    /// (code, message) of the refused call; an unexpected success is a failure.
    /// </summary>
    private static Task<(string Code, string Message)> Error<T>(Func<Task<T>> fn) =>
        IamFidelity.Error(fn, result => $"expected the call to be rejected, but it succeeded with {Py.Repr(result)}");
}
