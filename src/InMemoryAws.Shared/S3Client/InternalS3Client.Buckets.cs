using System.Net;
using InMemoryAws.S3.Model;

namespace InMemoryAws.S3;

internal sealed partial class InternalS3Client
{
    /// <summary>
    /// Creates a bucket in the request's region. Outside <c>us-east-1</c> the request must name that
    /// region as its <c>LocationConstraint</c> (<c>eu-west-1</c> also takes <c>EU</c>, its legacy name,
    /// which the .NET SDK sends for it); <c>us-east-1</c> takes no constraint, or any other region's. Bucket names are global: a name another account holds is <c>BucketAlreadyExists</c>,
    /// and one this account holds is <c>BucketAlreadyOwnedByYou</c>, except in <c>us-east-1</c>,
    /// which answers success.
    /// </summary>
    public override CreateBucketOutput CreateBucket(CreateBucketRequest request)
    {
        var name = request.Bucket ?? string.Empty;
        CheckCreateBucketSchema(request);
        if (request.CreateBucketConfiguration?.Bucket is not null)
        {
            return CreateDirectoryBucket(name, request);
        }

        CheckReservedBucketName(name, request);
        if (!S3BucketNames.IsValid(name))
        {
            throw S3Errors.InvalidBucketName(name);
        }

        var constraint = request.CreateBucketConfiguration?.LocationConstraint;
        string bucketRegion;
        if (Region == "us-east-1")
        {
            if (constraint == "us-east-1")
            {
                throw S3Errors.InvalidLocationConstraint(constraint);
            }

            bucketRegion = string.IsNullOrEmpty(constraint) ? "us-east-1" : constraint == "EU" ? "eu-west-1" : constraint!;
        }
        else if (string.IsNullOrEmpty(constraint))
        {
            throw S3Errors.IllegalLocationConstraint(null);
        }
        else if (!string.Equals(constraint, Region, StringComparison.Ordinal) && !(constraint == "EU" && Region == "eu-west-1"))
        {
            throw S3Errors.IllegalLocationConstraint(constraint);
        }
        else
        {
            bucketRegion = Region;
        }

        if (request.BucketNamespace == "account-regional")
        {
            CheckAccountRegionalName(name, bucketRegion);
        }

        if (request.CreateBucketConfiguration?.Tags is { } requestedTags)
        {
            CheckBucketTags(requestedTags, CreateBucketAwsPrefixRefusal);
        }

        lock (Store.Gate)
        {
            RequireCreate(name, request);
            if (Store.Buckets.TryGetValue(name, out var existing))
            {
                if (existing.OwnerId != OwnerId)
                {
                    throw S3Errors.BucketAlreadyExists(name);
                }

                if (Region != "us-east-1" || existing.Region != "us-east-1")
                {
                    throw S3Errors.BucketAlreadyOwnedByYou(name);
                }

                return new CreateBucketOutput { Location = "/" + name, BucketArn = existing.Arn };
            }

            var bucket = new S3Bucket(name, bucketRegion, OwnerId, NowToTheSecond) { LegacyEuConstraint = constraint == "EU" };
            if (request.ObjectLockEnabledForBucket == true)
            {
                bucket.ObjectLockEnabled = true;
                bucket.Versioning = "Enabled";
            }

            if (request.CreateBucketConfiguration?.Tags is { Count: > 0 } tags)
            {
                bucket.Tags = [.. tags];
            }

            OnBucketCreated(bucket, request);
            Store.Buckets.Add(name, bucket);
            return new CreateBucketOutput
            {
                Location = bucketRegion == "us-east-1" ? "/" + name : $"http://{name}.s3.amazonaws.com/",
                BucketArn = bucket.Arn,
            };
        }
    }

    /// <summary>
    /// Refuses what doesn't fit CreateBucket's request before anything else is checked: a
    /// <c>x-amz-bucket-namespace</c> other than <c>global</c> or <c>account-regional</c>
    /// (<c>InvalidNamespaceHeader</c>), and a bucket type, data redundancy or location type outside
    /// its enum (<c>MalformedXML</c>, as the configuration then fails the schema).
    /// </summary>
    private static void CheckCreateBucketSchema(CreateBucketRequest request)
    {
        if (request.BucketNamespace is { } ns && ns is not ("global" or "account-regional"))
        {
            throw new S3Exception(
                "InvalidNamespaceHeader",
                $"The x-amz-bucket-namespace header value {ns} is not valid. Only account-regional or global is supported.",
                HttpStatusCode.BadRequest);
        }

        var configuration = request.CreateBucketConfiguration;
        if (configuration?.Bucket?.Type is not (null or "Directory")
            || configuration?.Bucket?.DataRedundancy is not (null or "SingleAvailabilityZone" or "SingleLocalZone")
            || configuration?.Location?.Type is not (null or "AvailabilityZone" or "LocalZone"))
        {
            throw S3Errors.MalformedXml();
        }
    }

    /// <summary>
    /// A bucket in the account's regional namespace is named <c>prefix-account-region-an</c>, for the
    /// account and region it is created in.
    /// </summary>
    private void CheckAccountRegionalName(string name, string region)
    {
        const string Suffix = "-an";
        var account = $"-{_cloud.CurrentAccountId}-";
        var start = name.LastIndexOf(account, StringComparison.Ordinal) + account.Length;
        var named = start >= account.Length && name.EndsWith(Suffix, StringComparison.Ordinal) && name.Length - Suffix.Length > start
            ? name.Substring(start, name.Length - Suffix.Length - start)
            : null;
        if (named is null || !Http.AwsRequestRegion.IsRegionName(named))
        {
            throw new S3Exception(
                "InvalidNamespaceHeader",
                "The requested bucket name did not include the account-regional namespace suffix, but the provided x-amz-bucket-namespace header value is account-regional. " +
                "Specify -[accountId]-[region]-an as the bucket name suffix to create a bucket in your account-regional namespace, or remove the header.",
                HttpStatusCode.BadRequest);
        }

        if (named != region)
        {
            throw new S3Exception(
                "InvalidBucketNamespace",
                $"The requested bucket is an account-regional namespace bucket, but the requested region '{named}' does not match the current region '{region}'. " +
                "Specify the targeted region in the bucket name.",
                HttpStatusCode.BadRequest);
        }
    }

    /// <summary>Applies the rest of a CreateBucket request (ACL, object ownership, ...) to the new bucket.</summary>
    partial void OnBucketCreated(S3Bucket bucket, CreateBucketRequest request);

    /// <summary>
    /// Deletes an empty bucket: one with no objects, versions or delete markers, and, for a directory
    /// bucket, no multipart upload in progress.
    /// </summary>
    public override DeleteBucketOutput DeleteBucket(DeleteBucketRequest request)
    {
        lock (Store.Gate)
        {
            var bucket = GetBucket(request.Bucket);
            if (!bucket.IsEmpty || (bucket.IsDirectory && bucket.Uploads.Count > 0))
            {
                throw S3Errors.BucketNotEmpty(bucket.Name, versioned: bucket.Versioning is not null);
            }

            Store.Buckets.Remove(bucket.Name);
            return new DeleteBucketOutput();
        }
    }

    public override HeadBucketOutput HeadBucket(HeadBucketRequest request)
    {
        lock (Store.Gate)
        {
            var bucket = GetBucket(request.Bucket);
            return new HeadBucketOutput
            {
                BucketRegion = bucket.Region,
                AccessPointAlias = false,
                BucketArn = bucket.IsDirectory ? bucket.DirectoryArn(_cloud.CurrentAccountId) : bucket.Arn,
                BucketLocationType = bucket.IsDirectory ? "AvailabilityZone" : null,
                BucketLocationName = bucket.DirectoryZoneId,
            };
        }
    }

    /// <summary>
    /// The account's buckets in name order, in every region (or the one <c>BucketRegion</c> names, which
    /// must be the endpoint's own), paged by <c>MaxBuckets</c> with a continuation token. A request with
    /// no parameters gets the original listing, whose entries carry no <c>BucketRegion</c>. A regional
    /// endpoint reports a bucket's last configuration write as its CreationDate; <c>us-east-1</c>
    /// reports when it was created.
    /// </summary>
    public override ListBucketsOutput ListBuckets(ListBucketsRequest request)
    {
        if (request.MaxBuckets is < 1 or > 10000)
        {
            throw S3Errors.InvalidArgument("Argument max-buckets must be an integer between 1 and 10000", "max-buckets", request.MaxBuckets.Value.ToString(System.Globalization.CultureInfo.InvariantCulture));
        }

        if (request.BucketRegion is { } bucketRegion)
        {
            if (!IsAwsRegion(bucketRegion))
            {
                throw S3Errors.InvalidArgument($"Argument value {bucketRegion} is not a valid AWS Region", "bucket-region", bucketRegion);
            }

            if (!string.Equals(bucketRegion, Region, StringComparison.Ordinal))
            {
                throw S3Errors.InvalidArgument("Requests with bucket-region specified must be made to the corresponding regional endpoint", "bucket-region", bucketRegion);
            }
        }

        var withRegion = request.MaxBuckets is not null || request.ContinuationToken is not null || request.Prefix is not null || request.BucketRegion is not null;
        var regionalView = Region != "us-east-1";
        lock (Store.Gate)
        {
            RequireOnAccount("s3:ListAllMyBuckets", "arn:aws:s3:::*");
            var after = DecodeToken(request.ContinuationToken);
            var buckets = Store.Buckets.Values
                .Where(b => b.OwnerId == OwnerId && !b.IsDirectory)
                .Where(b => request.Prefix is null || b.Name.StartsWith(request.Prefix, StringComparison.Ordinal))
                .Where(b => request.BucketRegion is null || b.Region == request.BucketRegion)
                .OrderBy(b => b.Name, StringComparer.Ordinal)
                .Where(b => after is null || string.CompareOrdinal(b.Name, after) > 0)
                .ToList();
            var page = request.MaxBuckets is { } max ? buckets.Take(max).ToList() : buckets;
            return new ListBucketsOutput
            {
                Buckets =
                [
                    .. page.Select(b => new Bucket
                    {
                        Name = b.Name,
                        CreationDate = regionalView ? b.ConfigurationWritten ?? b.Created : b.Created,
                        BucketRegion = withRegion ? b.Region : null,
                        BucketArn = b.Arn,
                    }),
                ],
                Owner = Owner(),
                Prefix = request.Prefix,
                ContinuationToken = page.Count < buckets.Count ? EncodeToken(page[^1].Name) : null,
            };
        }
    }

    /// <summary>The bucket's region: empty for <c>us-east-1</c>, as S3 answers it.</summary>
    public override GetBucketLocationOutput GetBucketLocation(GetBucketLocationRequest request)
    {
        lock (Store.Gate)
        {
            if (string.IsNullOrEmpty(request.Bucket) || !Store.Buckets.TryGetValue(request.Bucket!, out var bucket))
            {
                throw S3Errors.NoSuchBucket(request.Bucket);
            }

            Authorize(bucket);
            // GetBucketLocation is answered from any region, and echoes a legacy EU constraint (the
            // bucket's region, which ListBuckets and HeadBucket name, is still eu-west-1).
            return new GetBucketLocationOutput
            {
                LocationConstraint = bucket.LegacyEuConstraint ? "EU" : bucket.Region == "us-east-1" ? null : bucket.Region,
            };
        }
    }

    /// <summary>Turns versioning on or suspends it; it can never be turned off again.</summary>
    public override PutBucketVersioningOutput PutBucketVersioning(PutBucketVersioningRequest request)
    {
        var configuration = request.VersioningConfiguration ?? throw S3Errors.MalformedXml();
        if (configuration.Status is not (null or "Enabled" or "Suspended") || configuration.MFADelete is not (null or "Enabled" or "Disabled"))
        {
            throw S3Errors.MalformedXml();
        }

        if (configuration.Status is null)
        {
            throw new S3Exception("IllegalVersioningConfigurationException", "The Versioning element must be specified", HttpStatusCode.BadRequest);
        }

        lock (Store.Gate)
        {
            var bucket = GetBucket(request.Bucket);
            if (configuration.Status == "Suspended" && bucket.ObjectLockEnabled)
            {
                throw new S3Exception("InvalidBucketState", "An Object Lock configuration is present on this bucket, so the versioning state cannot be changed.", HttpStatusCode.Conflict);
            }

            bucket.Versioning = configuration.Status;
            if (configuration.MFADelete is not null)
            {
                bucket.MfaDelete = configuration.MFADelete;
            }

            return new PutBucketVersioningOutput();
        }
    }

    public override GetBucketVersioningOutput GetBucketVersioning(GetBucketVersioningRequest request)
    {
        lock (Store.Gate)
        {
            var bucket = GetBucket(request.Bucket);
            return new GetBucketVersioningOutput { Status = bucket.Versioning, MFADelete = bucket.MfaDelete };
        }
    }

    /// <summary>
    /// A name shaped as AWS names its regions: a two-letter area, an optional partition label
    /// (<c>gov</c>, <c>iso</c>, <c>isob</c>, ...), a direction and a number, e.g. <c>ap-southeast-2</c>
    /// or <c>us-gov-west-1</c>.
    /// </summary>
    private static bool IsAwsRegion(string name) =>
        System.Text.RegularExpressions.Regex.IsMatch(
            name,
            "^[a-z]{2}(-gov|-iso[a-z]?)?-(north|south|east|west|central|northeast|northwest|southeast|southwest)-[0-9]{1,2}$",
            System.Text.RegularExpressions.RegexOptions.CultureInvariant);

    /// <summary>
    /// Records a bucket configuration write that succeeded: any PutBucket* or DeleteBucket* request
    /// other than DeleteBucket itself, and the public access block and Object Lock configuration.
    /// </summary>
    internal void NoteConfigurationWrite(string operation)
    {
        var configures = operation.StartsWith("PutBucket", StringComparison.Ordinal)
            || (operation.StartsWith("DeleteBucket", StringComparison.Ordinal) && operation != "DeleteBucket")
            || operation is "PutPublicAccessBlock" or "DeletePublicAccessBlock" or "PutObjectLockConfiguration";
        if (!configures || Request?.Bucket is not { } name)
        {
            return;
        }

        lock (Store.Gate)
        {
            if (Store.Buckets.TryGetValue(name, out var bucket))
            {
                bucket.ConfigurationWritten = NowToTheSecond;
            }
        }
    }

    private static string EncodeToken(string value) => Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(value));

    private static string? DecodeToken(string? token)
    {
        if (string.IsNullOrEmpty(token))
        {
            return null;
        }

        try
        {
            return System.Text.Encoding.UTF8.GetString(Convert.FromBase64String(token!));
        }
        catch (FormatException)
        {
            throw S3Errors.InvalidArgument("The continuation token provided is incorrect", "continuation-token", token);
        }
    }
}

/// <summary>S3's rules for general purpose bucket names.</summary>
internal static class S3BucketNames
{
    private static readonly string[] ReservedPrefixes = ["xn--", "sthree-", "amzn-s3-demo-"];
    private static readonly string[] ReservedSuffixes = ["-s3alias", "--ol-s3", ".mrap", "--x-s3", "--table-s3"];

    /// <summary>
    /// 3 to 63 lower-case letters, digits, dots and hyphens, starting and ending with a letter or
    /// digit, with no two dots together, not shaped like an IP address, and without a reserved prefix
    /// or suffix.
    /// </summary>
    public static bool IsValid(string name)
    {
        if (name.Length is < 3 or > 63)
        {
            return false;
        }

        foreach (var c in name)
        {
            if (c is not ((>= 'a' and <= 'z') or (>= '0' and <= '9') or '.' or '-'))
            {
                return false;
            }
        }

        if (!char.IsLetterOrDigit(name[0]) || !char.IsLetterOrDigit(name[^1]) || name.Contains("..", StringComparison.Ordinal)
            || name.Contains(".-", StringComparison.Ordinal) || name.Contains("-.", StringComparison.Ordinal))
        {
            return false;
        }

        if (System.Net.IPAddress.TryParse(name, out _) && name.Count(c => c == '.') == 3)
        {
            return false;
        }

        return !ReservedPrefixes.Any(p => name.StartsWith(p, StringComparison.Ordinal))
            && !ReservedSuffixes.Any(s => name.EndsWith(s, StringComparison.Ordinal));
    }
}

/// <summary>What CreateBucket keeps of its request beyond the bucket's region.</summary>
internal sealed partial class S3Bucket
{
    /// <summary>Whether the bucket was created with the legacy <c>EU</c> constraint, which GetBucketLocation echoes.</summary>
    public bool LegacyEuConstraint { get; init; }
}
