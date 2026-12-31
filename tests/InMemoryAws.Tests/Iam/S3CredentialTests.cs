using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Amazon.IdentityManagement;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using Amazon.S3;
using Amazon.S3.Model;
using Amazon.SecurityToken.Model;
using InMemoryAws.Http;
using Shouldly;

namespace InMemoryAws.Tests.Iam;

/// <summary>
/// Whom S3 takes a request to be from when it isn't signed with SigV4 and a user's own key: SigV2, which boto3
/// still presigns URLs and forms with, and the sessions CreateSession gives out for directory buckets.
/// </summary>
#pragma warning disable CA5350 // SigV2 is HMAC-SHA1.
#pragma warning disable CA2000 // A client owns its handler, and a form its parts.
public sealed class S3CredentialTests : IDisposable
{
    private const string DirectoryBucket = "zonal--use1-az4--x-s3";
    private const string Endpoint = "https://s3.us-east-1.amazonaws.com";
    private const string MayDoAnything = """{"Version":"2012-10-17","Statement":[{"Effect":"Allow","Action":"*","Resource":"*"}]}""";
    private const string MayOnlyCreateSessions = """{"Version":"2012-10-17","Statement":[{"Effect":"Allow","Action":"s3express:CreateSession","Resource":"*"}]}""";

    private readonly InMemoryAwsCloud _cloud = new() { IamEnforcement = IamEnforcement.Strict };
    private readonly AmazonS3Client _root;
    private readonly HttpClient _http;

    public S3CredentialTests()
    {
        _root = _cloud.CreateS3Client();
        _http = HttpFor(_cloud);
    }

    public void Dispose()
    {
        _root.Dispose();
        _http.Dispose();
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task ASigV2RequestIsHeldToItsUsersPolicies(bool presigned)
    {
        await ObjectAsync();
        var alice = await UserAsync(_cloud, "alice");
        var bob = await UserAsync(_cloud, "bob", MayDoAnything);

        (await GetAsync(alice, presigned)).ShouldBe("403 AccessDenied");
        (await GetAsync(bob, presigned)).ShouldBe("200 hello");
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task ASigV2SignatureMustBeRight(bool presigned)
    {
        await ObjectAsync();
        var bob = await UserAsync(_cloud, "bob", MayDoAnything);

        (await GetAsync(bob with { SecretKey = "wrong" }, presigned)).ShouldBe("403 SignatureDoesNotMatch");
        (await GetAsync(new Key("AKIANOBODYKNOWSTHIS0", "secret"), presigned)).ShouldBe("403 InvalidAccessKeyId");
    }

    [Test]
    [Arguments($"{Endpoint}/files/a%20file.txt", "/files/a%20file.txt", "")]
    [Arguments("https://files.s3.us-east-1.amazonaws.com/a%20file.txt", "/files/a%20file.txt", "")]
    [Arguments($"{Endpoint}/files/a%20file.txt?versionId=null&response-content-type=text%2Fcsv", "/files/a%20file.txt?response-content-type=text/csv&versionId=null", "")]
    [Arguments($"{Endpoint}/files/a%20file.txt?x-amz-checksum-mode=ENABLED", "/files/a%20file.txt", "x-amz-checksum-mode:ENABLED\n")]
    public async Task ASigV2UrlSignsItsBucketItsSubresourcesAndItsAmzParameters(string address, string resource, string amzHeaders)
    {
        ArgumentNullException.ThrowIfNull(address);
        await ObjectAsync("a file.txt");
        var bob = await UserAsync(_cloud, "bob", MayDoAnything);

        (await SendAsync(_http, Presigned(bob, address, resource, amzHeaders))).ShouldBe("200 hello");
    }

    [Test]
    public async Task ASigV2UrlExpires()
    {
        await ObjectAsync();
        var bob = await UserAsync(_cloud, "bob", MayDoAnything);

        (await SendAsync(_http, Presigned(bob, $"{Endpoint}/files/a", "/files/a", expiresIn: -5))).ShouldBe("403 AccessDenied");
    }

    [Test]
    public async Task ASigV2UrlOfASessionCarriesItsToken()
    {
        await ObjectAsync();
        var bob = await UserAsync(_cloud, "bob", MayDoAnything);
        using var sts = _cloud.CreateStsClient(new BasicAWSCredentials(bob.Id, bob.SecretKey));
        var session = (await sts.GetSessionTokenAsync(new GetSessionTokenRequest())).Credentials;
        var key = new Key(session.AccessKeyId, session.SecretAccessKey);
        var url = $"{Endpoint}/files/a?x-amz-security-token={Uri.EscapeDataString(session.SessionToken)}";

        (await SendAsync(_http, Presigned(key, url, "/files/a", $"x-amz-security-token:{session.SessionToken}\n"))).ShouldBe("200 hello");
        (await SendAsync(_http, Presigned(key, $"{Endpoint}/files/a", "/files/a"))).ShouldStartWith("400 InvalidToken");
    }

    [Test]
    [Arguments(IamEnforcement.Off, "200 hello")]
    [Arguments(IamEnforcement.Audit, "200 hello")]
    [Arguments(IamEnforcement.Strict, "403 InvalidAccessKeyId")]
    public async Task OnlyStrictRefusesASigV2KeyTheCloudDidNotIssue(IamEnforcement level, string expected)
    {
        var cloud = new InMemoryAwsCloud { IamEnforcement = level };
        await ObjectAsync(cloud: cloud);
        using var http = HttpFor(cloud);

        (await SendAsync(http, Presigned(new Key("test", "test"), $"{Endpoint}/files/a", "/files/a"))).ShouldBe(expected);

        cloud.IamAudit.Entries.Select(entry => entry.Principal).ShouldBe(level == IamEnforcement.Audit ? ["test"] : []);
    }

    [Test]
    public async Task ASigV2FormIsHeldToItsUsersPolicies()
    {
        await _root.PutBucketAsync("files");
        var alice = await UserAsync(_cloud, "alice");
        var bob = await UserAsync(_cloud, "bob", MayDoAnything);

        (await PostAsync(alice)).ShouldBe("403 AccessDenied");
        (await PostAsync(bob with { SecretKey = "wrong" })).ShouldBe("403 SignatureDoesNotMatch");
        (await PostAsync(new Key("AKIANOBODYKNOWSTHIS0", "secret"))).ShouldBe("403 InvalidAccessKeyId");
        (await PostAsync(bob)).ShouldBe("204 ");

        // Naming a SigV4 credential as well, without its signature, is no way round.
        (await PostAsync(alice, ("x-amz-credential", $"{alice.Id}/20260101/us-east-1/s3/aws4_request"))).ShouldBe("403 AccessDenied");
    }

    [Test]
    public async Task AnExpressSessionIsNothingOutsideItsBucket()
    {
        await ObjectAsync();
        var session = await ExpressSessionAsync();
        using var client = _cloud.CreateS3Client(new SessionAWSCredentials(session.AccessKeyId, session.SecretAccessKey, session.SessionToken));

        var refused = new[]
        {
            await Should.ThrowAsync<AmazonS3Exception>(() => client.GetObjectAsync("files", "a")),
            await Should.ThrowAsync<AmazonS3Exception>(() => client.DeleteObjectAsync("files", "a")),
            await Should.ThrowAsync<AmazonS3Exception>(() => client.ListBucketsAsync()),
        };

        refused.Select(error => error.ErrorCode).ShouldAllBe(code => code == "InvalidAccessKeyId");
    }

    [Test]
    public async Task AnExpressSessionWorksInItsBucketButCopiesNothingIntoIt()
    {
        await ObjectAsync();
        var session = await ExpressSessionAsync();

        (await ZonalAsync(session, HttpMethod.Put, "/b", session.SessionToken)).ShouldBe("200 ");
        (await ZonalAsync(session, HttpMethod.Get, "/b", session.SessionToken)).ShouldBe("200 ");
        (await ZonalAsync(session, HttpMethod.Get, "/b", token: null)).ShouldBe("403 InvalidAccessKeyId");
        (await ZonalAsync(session, HttpMethod.Get, "/b", "another")).ShouldBe("403 AccessDenied");
        (await ZonalAsync(session, HttpMethod.Get, "/?session", session.SessionToken)).ShouldBe("403 InvalidAccessKeyId");
        (await ZonalAsync(session, HttpMethod.Put, "/copy", session.SessionToken, copySource: "/files/a")).ShouldBe("403 AccessDenied");
    }

    private static HttpClient HttpFor(InMemoryAwsCloud cloud) => new(new InMemoryAwsHttpMessageHandler(cloud, AwsServiceType.S3));

    private static async Task<Key> UserAsync(InMemoryAwsCloud cloud, string name, string? policy = null)
    {
        using var iam = cloud.CreateIamClient();
        await iam.CreateUserAsync(new CreateUserRequest(name));
        if (policy is not null)
        {
            await iam.PutUserPolicyAsync(new PutUserPolicyRequest(name, "inline", policy));
        }

        var key = (await iam.CreateAccessKeyAsync(new CreateAccessKeyRequest { UserName = name })).AccessKey;
        return new Key(key.AccessKeyId, key.SecretAccessKey);
    }

    private async Task ObjectAsync(string key = "a", InMemoryAwsCloud? cloud = null)
    {
        using var root = (cloud ?? _cloud).CreateS3Client();
        await root.PutBucketAsync("files");
        await root.PutObjectAsync(new PutObjectRequest { BucketName = "files", Key = key, ContentBody = "hello" });
    }

    private async Task<SessionCredentials> ExpressSessionAsync()
    {
        await _root.PutBucketAsync(new PutBucketRequest
        {
            BucketName = DirectoryBucket,
            PutBucketConfiguration = new PutBucketConfiguration
            {
                Location = new LocationInfo { Name = "use1-az4", Type = LocationType.AvailabilityZone },
                BucketInfo = new BucketInfo { Type = BucketType.Directory, DataRedundancy = DataRedundancy.SingleAvailabilityZone },
            },
        });
        var alice = await UserAsync(_cloud, "alice", MayOnlyCreateSessions);
        using var client = _cloud.CreateS3Client(new BasicAWSCredentials(alice.Id, alice.SecretKey));
        return (await client.CreateSessionAsync(new CreateSessionRequest { BucketName = DirectoryBucket })).Credentials;
    }

    private async Task<string> ZonalAsync(SessionCredentials session, HttpMethod method, string path, string? token, string? copySource = null)
    {
        using var request = new HttpRequestMessage(method, $"https://{DirectoryBucket}.s3express-use1-az4.us-east-1.amazonaws.com{path}");
        request.Headers.TryAddWithoutValidation(
            "Authorization", $"AWS4-HMAC-SHA256 Credential={session.AccessKeyId}/20260101/us-east-1/s3express/aws4_request, SignedHeaders=host, Signature=0");
        if (token is not null)
        {
            request.Headers.Add("x-amz-s3session-token", token);
        }

        if (copySource is not null)
        {
            request.Headers.Add("x-amz-copy-source", copySource);
        }

        return await SendAsync(_http, request);
    }

    private async Task<string> GetAsync(Key key, bool presigned)
    {
        if (presigned)
        {
            return await SendAsync(_http, Presigned(key, $"{Endpoint}/files/a", "/files/a"));
        }

        var date = DateTimeOffset.UtcNow.ToString("R", CultureInfo.InvariantCulture);
        using var request = new HttpRequestMessage(HttpMethod.Get, $"{Endpoint}/files/a");
        request.Headers.TryAddWithoutValidation("Date", date);
        request.Headers.TryAddWithoutValidation("Authorization", $"AWS {key.Id}:{key.Sign($"GET\n\n\n{date}\n/files/a")}");
        return await SendAsync(_http, request);
    }

    /// <summary>A URL as botocore's <c>HmacV1QueryAuth</c> presigns it.</summary>
    private static Uri Presigned(Key key, string address, string resource, string amzHeaders = "", int expiresIn = 3600)
    {
        var expires = DateTimeOffset.UtcNow.AddSeconds(expiresIn).ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture);
        var signature = Uri.EscapeDataString(key.Sign($"GET\n\n\n{expires}\n{amzHeaders}{resource}"));
        return new Uri($"{address}{(address.Contains('?', StringComparison.Ordinal) ? '&' : '?')}AWSAccessKeyId={key.Id}&Signature={signature}&Expires={expires}");
    }

    private async Task<string> PostAsync(Key key, params (string Name, string Value)[] more)
    {
        var expiration = DateTime.UtcNow.AddHours(1).ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture);
        var conditions = string.Concat(more.Select(field => $$""",{"{{field.Name}}":"{{field.Value}}"}"""));
        var policy = Convert.ToBase64String(Encoding.UTF8.GetBytes($$"""{"expiration":"{{expiration}}","conditions":[{"bucket":"files"},{"key":"a"}{{conditions}}]}"""));
        using var form = new MultipartFormDataContent();
        foreach (var (name, value) in new[] { ("key", "a"), ("AWSAccessKeyId", key.Id), ("policy", policy), ("signature", key.Sign(policy)) }.Concat(more))
        {
            form.Add(new StringContent(value), name);
        }

        form.Add(new ByteArrayContent("hello"u8.ToArray()), "file", "a");
        using var request = new HttpRequestMessage(HttpMethod.Post, $"{Endpoint}/files") { Content = form };
        return await SendAsync(_http, request);
    }

    private static async Task<string> SendAsync(HttpClient http, Uri url)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        return await SendAsync(http, request);
    }

    /// <summary>The answer's status, and its body or the code of its error.</summary>
    private static async Task<string> SendAsync(HttpClient http, HttpRequestMessage request)
    {
        using var response = await http.SendAsync(request);
        var body = await response.Content.ReadAsStringAsync();
        return $"{(int)response.StatusCode} {(response.IsSuccessStatusCode ? body : System.Xml.Linq.XElement.Parse(body).Element("Code")!.Value)}";
    }

    private sealed record Key(string Id, string SecretKey)
    {
        public string Sign(string text) => Convert.ToBase64String(HMACSHA1.HashData(Encoding.UTF8.GetBytes(SecretKey), Encoding.UTF8.GetBytes(text)));
    }
}
