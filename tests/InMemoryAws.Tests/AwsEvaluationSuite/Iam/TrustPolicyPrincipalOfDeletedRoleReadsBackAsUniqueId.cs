// Translated from behavioral/iam/check_trust_policy_principal_of_deleted_role_reads_back_as_unique_id.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.IdentityManagement;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.trust-policy-principal-of-deleted-role-reads-back-as-unique-id</summary>
[Category("AwsEvaluationSuite")]
public sealed class TrustPolicyPrincipalOfDeletedRoleReadsBackAsUniqueId
{
    // : A delete reaches every read within seconds; the bound only stops a hung poll.
    private const double PropagateS = 30.0;
    private static readonly JsonNode? LambdaTrust = new JsonObject
    {
        ["Version"] = "2012-10-17",
        ["Statement"] = new JsonArray(new JsonObject
        {
            ["Effect"] = "Allow",
            ["Principal"] = new JsonObject { ["Service"] = "lambda.amazonaws.com" },
            ["Action"] = "sts:AssumeRole",
        }),
    };

    /// <summary>
    /// A trust policy naming a role by ARN stores its unique id: while the role exists GetRole shows the
    /// ARN, after it is deleted GetRole shows the role's RoleId, and recreating a role at the same ARN
    /// relinks the stored principal back to that ARN. Reference:
    /// https://docs.aws.amazon.com/IAM/latest/UserGuide/reference_policies_elements_principal.html
    /// </summary>
    [Test]
    [DisplayName("iam.trust-policy-principal-of-deleted-role-reads-back-as-unique-id")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var trusted = FidelityContext.UniqueName("sim2real-behav-trusted-");
        var truster = FidelityContext.UniqueName("sim2real-behav-truster-");

        var made = await iam.CreateRoleAsync(new CreateRoleRequest { RoleName = trusted, AssumeRolePolicyDocument = Dumps(LambdaTrust) });
        ctx.OnCleanup(Teardown(() => iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = trusted }), "NoSuchEntity"));
        var trustedArn = made.Role.Arn;
        var trustedId = made.Role.RoleId;
        JsonNode? trust = new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject
            {
                ["Effect"] = "Allow",
                ["Principal"] = new JsonObject { ["AWS"] = trustedArn },
                ["Action"] = "sts:AssumeRole",
            }),
        };
        await CreateRoleNamingPrincipal(iam, truster, Dumps(trust), trustedArn);
        ctx.OnCleanup(Teardown(() => iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = truster }), "NoSuchEntity"));
        var shown = await Principal(iam, truster);
        Ensure(Py.Equal(shown, trustedArn), $"while the trusted role exists GetRole shows its ARN, got {Py.Repr(shown)}");

        await iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = trusted });
        var deadline = FidelityTime.Monotonic() + PropagateS;

        while (Py.Equal((shown = await Principal(iam, truster)), trustedArn) && FidelityTime.Monotonic() < deadline)
        {
            await FidelityTime.Delay(TimeSpan.FromSeconds(2.0));
        }

        Ensure(
            Py.Equal(shown, trustedId),
            $"after deleting the trusted role the principal must read back as its RoleId {Py.Repr(trustedId)}, got {Py.Repr(shown)}");

        var recreated = await iam.CreateRoleAsync(new CreateRoleRequest { RoleName = trusted, AssumeRolePolicyDocument = Dumps(LambdaTrust) });
        Ensure(recreated.Role.RoleId != trustedId, "a recreated role gets a new RoleId");
        deadline = FidelityTime.Monotonic() + PropagateS;

        while (Py.Equal((shown = await Principal(iam, truster)), trustedId) && FidelityTime.Monotonic() < deadline)
        {
            await FidelityTime.Delay(TimeSpan.FromSeconds(2.0));
        }

        Ensure(Py.Equal(shown, trustedArn), $"a role recreated at the same ARN relinks the stored principal back to that ARN, got {Py.Repr(shown)}");
    }

    private static async Task<JsonNode?> Principal(AmazonIdentityManagementServiceClient iam, string role)
    {
        return Document((await iam.GetRoleAsync(new GetRoleRequest { RoleName = role })).Role.AssumeRolePolicyDocument)!["Statement"]![0]!["Principal"]!["AWS"];
    }

    /// <summary>
    /// CreateRole, retrying while the named principal ARN has not yet propagated to IAM.
    /// </summary>
    private static async Task<CreateRoleResponse> CreateRoleNamingPrincipal(AmazonIdentityManagementServiceClient iam, string role, string trust, string principalArn)
    {
        var transient = ("MalformedPolicyDocument", $"Invalid principal in policy: \"AWS\":\"{principalArn}\"");

        foreach (var attempt in Enumerable.Range(0, 10))
        {
            try
            {
                return await iam.CreateRoleAsync(new CreateRoleRequest { RoleName = role, AssumeRolePolicyDocument = trust });
            }
            catch (AmazonServiceException exc)
            {
                var err = exc;

                if (transient != (err.ErrorCode, err.Message) || attempt == 9)
                {
                    throw;
                }

                await FidelityTime.Delay(TimeSpan.FromSeconds(Math.Min(2.0 * (attempt + 1), 10.0)));
            }
        }

        throw Fail("unreachable: the last attempt returns or throws");
    }
}
