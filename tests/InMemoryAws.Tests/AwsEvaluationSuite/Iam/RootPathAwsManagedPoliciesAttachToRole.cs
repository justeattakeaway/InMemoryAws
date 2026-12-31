// Translated from behavioral/iam/check_root_path_aws_managed_policies_attach_to_role.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Amazon.IdentityManagement;
using Amazon.IdentityManagement.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.root-path-aws-managed-policies-attach-to-role</summary>
[Category("AwsEvaluationSuite")]
public sealed class RootPathAwsManagedPoliciesAttachToRole
{
    private const string Check = "root-path-aws-managed-policies-attach-to-role";

    private static readonly (string, string, string, string) RootPathPolicies = ("IAMUserChangePassword", "IAMSelfManageServiceSpecificCredentials", "AmazonSSMReadOnlyAccess", "AmazonVPCCrossAccountNetworkInterfaceOperations");
    private static readonly Regex VersionId = new Regex(@"^v[1-9][0-9]*$", RegexOptions.CultureInvariant);

    /// <summary>
    /// Four narrow root-path AWS managed policies read back as attachable at Path '/' with a default
    /// version, attach to one role, and list back as exactly that set. Reference:
    /// https://docs.aws.amazon.com/aws-managed-policy/latest/reference/IAMUserChangePassword.html
    /// Reference:
    /// https://docs.aws.amazon.com/aws-managed-policy/latest/reference/IAMSelfManageServiceSpecificCredentials.html
    /// Reference:
    /// https://docs.aws.amazon.com/aws-managed-policy/latest/reference/AmazonSSMReadOnlyAccess.html
    /// Reference:
    /// https://docs.aws.amazon.com/aws-managed-policy/latest/reference/AmazonVPCCrossAccountNetworkInterfaceOperations.html
    /// </summary>
    [Test]
    [DisplayName("iam.root-path-aws-managed-policies-attach-to-role")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var role = FidelityContext.UniqueName("sim2real-rootmp-");
        JsonNode? trust = new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject
            {
                ["Effect"] = "Allow",
                ["Principal"] = new JsonObject { ["Service"] = "lambda.amazonaws.com" },
                ["Action"] = "sts:AssumeRole",
                ["Condition"] = new JsonObject { ["StringEquals"] = new JsonObject { ["aws:SourceAccount"] = ctx.Account } },
            }),
        };
        var created = (await iam.CreateRoleAsync(new CreateRoleRequest
        {
            RoleName = role,
            AssumeRolePolicyDocument = Dumps(trust),
            Tags = [new Tag { Key = "sim2real", Value = Check }],
        })).Role;
        ctx.OnCleanup(Teardown(() => iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = role }), "NoSuchEntity"));
        var partition = created.Arn.Split(":").ToList()[1];
        var arns = new[]
        {
            RootPathPolicies.Item1,
            RootPathPolicies.Item2,
            RootPathPolicies.Item3,
            RootPathPolicies.Item4,
        }.ToDictionary(name => name, name => $"arn:{partition}:iam::aws:policy/{name}");

        foreach (var (name, arn) in arns)
        {
            var policy = (await iam.GetPolicyAsync(new GetPolicyRequest { PolicyArn = arn })).Policy;
            Ensure(policy.PolicyName == name, $"GetPolicy({arn}) PolicyName {Py.Repr(policy.PolicyName)}");
            Ensure(policy.Arn == arn, $"GetPolicy({arn}) Arn {Py.Repr(policy.Arn)}");
            Ensure(policy.Path == "/", $"{name} Path {Py.Repr(policy.Path)}, expected '/'");
            Ensure(policy.IsAttachable == true, $"{name} IsAttachable {Py.Repr(policy.IsAttachable)}");
            var defaultVersion = policy.DefaultVersionId;
            Ensure(Py.MatchStart(VersionId, defaultVersion).Success, $"{name} DefaultVersionId {Py.Repr(defaultVersion)} is not v<N>");
            var version = (await iam.GetPolicyVersionAsync(new GetPolicyVersionRequest { PolicyArn = arn, VersionId = defaultVersion })).PolicyVersion;
            Ensure(
                version.VersionId == defaultVersion && version.IsDefaultVersion == true,
                $"{name} version {Py.Repr(defaultVersion)} read back as {Py.Repr(version.VersionId)}, IsDefaultVersion {Py.Repr(version.IsDefaultVersion)}");
        }

        Ensure((await AttachedPairs(iam, role)).SetEquals([]), "a new role already lists attached policies");

        foreach (var arn in arns.Values)
        {
            await iam.AttachRolePolicyAsync(new AttachRolePolicyRequest { RoleName = role, PolicyArn = arn });
            ctx.OnCleanup(Teardown(
                () => iam.DetachRolePolicyAsync(new DetachRolePolicyRequest { RoleName = role, PolicyArn = arn }),
                "NoSuchEntity"));
        }

        var expected = arns.Select(x => (x.Key, x.Value)).ToHashSet();
        var listed = await AttachedPairs(iam, role);
        Ensure(listed.SetEquals(expected), $"ListAttachedRolePolicies gave {Py.Repr(listed)}");
    }

    /// <summary>
    /// Every (PolicyName, PolicyArn) attached to `role`, across all pages.
    /// </summary>
    private static async Task<HashSet<(string, string)>> AttachedPairs(AmazonIdentityManagementServiceClient iam, string role)
    {
        var found = new HashSet<(string, string)>();

        await foreach (var page in iam.Paginators.ListAttachedRolePolicies(new ListAttachedRolePoliciesRequest { RoleName = role }).Responses)
        {
            foreach (var item in (page.AttachedPolicies ?? []))
            {
                found.Add((item.PolicyName, item.PolicyArn));
            }
        }

        return found;
    }
}
