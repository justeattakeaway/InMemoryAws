using Amazon.IdentityManagement;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using Amazon.SecurityToken;
using Amazon.SecurityToken.Model;
using Microsoft.Extensions.Time.Testing;
using Shouldly;

namespace InMemoryAws.Tests.Iam;

/// <summary>STS through the AWS SDK's client: the credentials it gives, and what they can do.</summary>
public sealed class StsClientTests : IDisposable
{
    private const string TrustAccount =
        """{"Version":"2012-10-17","Statement":[{"Effect":"Allow","Principal":{"AWS":"arn:aws:iam::000000000000:root"},"Action":["sts:AssumeRole","sts:TagSession"]}]}""";

    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero));
    private readonly InMemoryAwsCloud _cloud;
    private readonly AmazonIdentityManagementServiceClient _iam;
    private readonly AmazonSecurityTokenServiceClient _sts;

    public StsClientTests()
    {
        _cloud = new InMemoryAwsCloud { TimeProvider = _time, IamEnforcement = IamEnforcement.Strict };
        _iam = _cloud.CreateIamClient();
        _sts = _cloud.CreateStsClient();
    }

    public void Dispose()
    {
        _iam.Dispose();
        _sts.Dispose();
    }

    [Test]
    public async Task AnAssumedRoleIsWhoItsCredentialsSayUntilTheyExpire()
    {
        var role = await CreateRoleAsync("worker", TrustAccount);

        var assumed = await _sts.AssumeRoleAsync(new AssumeRoleRequest { RoleArn = role.Arn, RoleSessionName = "job-1", DurationSeconds = 900 });
        using var sts = _cloud.CreateStsClient(assumed.Credentials);
        var identity = await sts.GetCallerIdentityAsync(new GetCallerIdentityRequest());
        _time.Advance(TimeSpan.FromSeconds(900));
        var expired = await Should.ThrowAsync<AmazonSecurityTokenServiceException>(() => sts.GetCallerIdentityAsync(new GetCallerIdentityRequest()));

        assumed.AssumedRoleUser.Arn.ShouldBe("arn:aws:sts::000000000000:assumed-role/worker/job-1");
        assumed.Credentials.AccessKeyId.ShouldStartWith("ASIA");
        identity.Arn.ShouldBe(assumed.AssumedRoleUser.Arn);
        identity.UserId.ShouldBe($"{role.RoleId}:job-1");
        expired.ErrorCode.ShouldBe("ExpiredToken");
    }

    [Test]
    public async Task ARoleThatDoesNotTrustTheCallerIsRefusedLikeAMissingOne()
    {
        const string trustLambda =
            """{"Version":"2012-10-17","Statement":[{"Effect":"Allow","Principal":{"Service":"lambda.amazonaws.com"},"Action":"sts:AssumeRole"}]}""";
        var role = await CreateRoleAsync("function", trustLambda);

        var untrusted = await Should.ThrowAsync<AmazonSecurityTokenServiceException>(() => AssumeAsync(role.Arn));
        var missing = await Should.ThrowAsync<AmazonSecurityTokenServiceException>(() => AssumeAsync("arn:aws:iam::000000000000:role/missing"));

        untrusted.ErrorCode.ShouldBe("AccessDenied");
        untrusted.Message.ShouldBe(
            $"User: arn:aws:iam::000000000000:root is not authorized to perform: sts:AssumeRole on resource: {role.Arn}");
        missing.Message.ShouldBe(untrusted.Message.Replace("function", "missing", StringComparison.Ordinal));
    }

    [Test]
    public async Task ASessionPolicyCapsWhatTheRoleMayDo()
    {
        var role = await CreateRoleAsync("admin", TrustAccount);
        await _iam.AttachRolePolicyAsync(new AttachRolePolicyRequest { RoleName = "admin", PolicyArn = "arn:aws:iam::aws:policy/AdministratorAccess" });

        var assumed = await _sts.AssumeRoleAsync(new AssumeRoleRequest
        {
            RoleArn = role.Arn,
            RoleSessionName = "reader",
            Policy = """{"Version":"2012-10-17","Statement":[{"Effect":"Allow","Action":"iam:List*","Resource":"*"}]}""",
        });
        using var iam = _cloud.CreateIamClient(assumed.Credentials);

        (await iam.ListRolesAsync()).Roles.ShouldHaveSingleItem();
        (await Should.ThrowAsync<AmazonIdentityManagementServiceException>(() => iam.CreateUserAsync(new CreateUserRequest("alice"))))
            .Message.ShouldContain("because no session policy allows the iam:CreateUser action");
        assumed.SessionTokenUtilization!.Value.ShouldBeInRange(1, 99);
    }

    [Test]
    public async Task DeletingARoleEndsItsSessions()
    {
        var role = await CreateRoleAsync("worker", TrustAccount);
        await _iam.PutRolePolicyAsync(new PutRolePolicyRequest
        {
            RoleName = "worker",
            PolicyName = "list",
            PolicyDocument = """{"Version":"2012-10-17","Statement":[{"Effect":"Allow","Action":"iam:ListUsers","Resource":"*"}]}""",
        });
        using var iam = _cloud.CreateIamClient((await AssumeAsync(role.Arn)).Credentials);
        await iam.ListUsersAsync();

        await _iam.DeleteRolePolicyAsync(new DeleteRolePolicyRequest { RoleName = "worker", PolicyName = "list" });
        await _iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = "worker" });

        (await Should.ThrowAsync<AmazonIdentityManagementServiceException>(() => iam.ListUsersAsync())).ErrorCode.ShouldBe("InvalidClientTokenId");
    }

    [Test]
    public async Task ASessionTokenActsAsItsUserAndAFederatedUserByItsPolicy()
    {
        await _iam.CreateUserAsync(new CreateUserRequest("alice"));
        await _iam.AttachUserPolicyAsync(new AttachUserPolicyRequest { UserName = "alice", PolicyArn = "arn:aws:iam::aws:policy/AdministratorAccess" });
        var key = (await _iam.CreateAccessKeyAsync(new CreateAccessKeyRequest { UserName = "alice" })).AccessKey;
        using var alice = _cloud.CreateStsClient(new BasicAWSCredentials(key.AccessKeyId, key.SecretAccessKey));

        using var session = _cloud.CreateStsClient((await alice.GetSessionTokenAsync()).Credentials);
        var federated = await alice.GetFederationTokenAsync(new GetFederationTokenRequest("guest"));
        using var guest = _cloud.CreateIamClient(federated.Credentials);

        (await session.GetCallerIdentityAsync(new GetCallerIdentityRequest())).Arn.ShouldBe("arn:aws:iam::000000000000:user/alice");
        federated.FederatedUser.Arn.ShouldBe("arn:aws:sts::000000000000:federated-user/guest");
        await Should.ThrowAsync<AmazonIdentityManagementServiceException>(() => guest.ListUsersAsync());
        (await Should.ThrowAsync<AmazonSecurityTokenServiceException>(() => session.GetSessionTokenAsync()))
            .Message.ShouldBe("Cannot call GetSessionToken with session credentials");
    }

    [Test]
    public async Task AnMfaCodeIsNeverRightAsTheCloudHoldsNoDevice()
    {
        var refused = await Should.ThrowAsync<AmazonSecurityTokenServiceException>(
            () => _sts.GetSessionTokenAsync(new GetSessionTokenRequest { SerialNumber = "arn:aws:iam::000000000000:mfa/alice", TokenCode = "123456" }));

        refused.ErrorCode.ShouldBe("AccessDenied");
        refused.Message.ShouldStartWith("MultiFactorAuthentication failed, unable to validate MFA code.");
    }

    [Test]
    public async Task ACharacterXmlCannotCarryIsReplacedInTheRefusal()
    {
        var name = "job" + (char)1;

        var refused = await Should.ThrowAsync<AmazonSecurityTokenServiceException>(
            () => _sts.AssumeRoleAsync(new AssumeRoleRequest { RoleArn = "arn:aws:iam::000000000000:role/worker", RoleSessionName = name }));

        refused.ErrorCode.ShouldBe("ValidationError");
        refused.Message.ShouldContain("Value 'job\uFFFD' at 'roleSessionName'");
    }

    private async Task<Role> CreateRoleAsync(string name, string trust) =>
        (await _iam.CreateRoleAsync(new CreateRoleRequest { RoleName = name, AssumeRolePolicyDocument = trust })).Role;

    private Task<AssumeRoleResponse> AssumeAsync(string roleArn) =>
        _sts.AssumeRoleAsync(new AssumeRoleRequest { RoleArn = roleArn, RoleSessionName = "test" });
}
