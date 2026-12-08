using System.Security.Claims;
using Amazon;
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using Amazon.Runtime;
using Amazon.S3;
using Amazon.S3.Model;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.IdentityModel.Tokens;

var builder = WebApplication.CreateBuilder(args);



var entraClientId = Environment.GetEnvironmentVariable("ENTRA_CLIENT_ID") ?? "";
var awsRegionName = Environment.GetEnvironmentVariable("AWS_REGION") ?? "eu-central-1";
var awsAccessKey = Environment.GetEnvironmentVariable("AWS_ACCESS_KEY_ID") ?? "";
var awsSecretKey = Environment.GetEnvironmentVariable("AWS_SECRET_ACCESS_KEY") ?? "";
var s3BucketName = Environment.GetEnvironmentVariable("AWS_S3_BUCKET") ?? "";
var dynamoTableName = Environment.GetEnvironmentVariable("AWS_DYNAMODB_TABLE") ?? "MultiCloudPhotoVaultMetadata";



builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(options =>
    {
        options.MetadataAddress = "https://login.microsoftonline.com/common/v2.0/.well-known/openid-configuration";
        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer = true,
            IssuerValidator = (issuer, securityToken, validationParameters) =>
            {
                if (issuer.StartsWith("https://login.microsoftonline.com/", StringComparison.OrdinalIgnoreCase) ||
                    issuer.StartsWith("https://sts.windows.net/", StringComparison.OrdinalIgnoreCase))
                {
                    return issuer;
                }
                throw new SecurityTokenInvalidIssuerException($"Invalid issuer: {issuer}");
            },
            ValidateAudience = true,
            ValidAudiences = new[] { entraClientId, $"api://{entraClientId}" },
            ValidateLifetime = true
        };
    });

builder.Services.AddAuthorization();


builder.Services.AddCors(options =>
{
    options.AddDefaultPolicy(policy =>
        policy.AllowAnyOrigin().AllowAnyHeader().AllowAnyMethod());
});



var awsRegion = RegionEndpoint.GetBySystemName(awsRegionName);
if (!string.IsNullOrWhiteSpace(awsAccessKey) && !string.IsNullOrWhiteSpace(awsSecretKey))
{
    var creds = new BasicAWSCredentials(awsAccessKey, awsSecretKey);
    builder.Services.AddSingleton<IAmazonS3>(_ => new AmazonS3Client(creds, awsRegion));
    builder.Services.AddSingleton<IAmazonDynamoDB>(_ => new AmazonDynamoDBClient(creds, awsRegion));
}
else
{
    builder.Services.AddSingleton<IAmazonS3>(_ => new AmazonS3Client(awsRegion));
    builder.Services.AddSingleton<IAmazonDynamoDB>(_ => new AmazonDynamoDBClient(awsRegion));
}

var app = builder.Build();

app.UseCors();
app.UseAuthentication();
app.UseAuthorization();

static string GetUserId(ClaimsPrincipal user) =>
    user.FindFirst("oid")?.Value
    ?? user.FindFirst("http://schemas.microsoft.com/identity/claims/objectidentifier")?.Value
    ?? user.FindFirst(ClaimTypes.NameIdentifier)?.Value
    ?? user.FindFirst("sub")?.Value
    ?? "anonymous";



app.MapGet("/health", () => Results.Ok(new
{
    status = "Healthy",
    computeCloud = "Google Cloud Run",
    storageAndDbCloud = "AWS S3 + DynamoDB",
    timestamp = DateTime.UtcNow
}));



app.MapGet("/api/photos", async (ClaimsPrincipal user, IAmazonDynamoDB dynamo, IAmazonS3 s3) =>
{
    var userId = GetUserId(user);

    var response = await dynamo.QueryAsync(new QueryRequest
    {
        TableName = dynamoTableName,
        KeyConditionExpression = "UserId = :uid",
        ExpressionAttributeValues = new Dictionary<string, AttributeValue>
        {
            [":uid"] = new AttributeValue { S = userId }
        }
    });

    var photos = response.Items.Select(item =>
    {
        var originalKey = item.GetValueOrDefault("OriginalKey")?.S ?? "";
        var thumbnailKey = item.GetValueOrDefault("ThumbnailKey")?.S ?? "";
        var status = item.GetValueOrDefault("Status")?.S ?? "UPLOADED";

        string originalUrl = string.IsNullOrEmpty(originalKey) ? "" : s3.GetPreSignedURL(new GetPreSignedUrlRequest
        {
            BucketName = s3BucketName,
            Key = originalKey,
            Expires = DateTime.UtcNow.AddMinutes(30)
        });

        string thumbnailUrl = string.IsNullOrEmpty(thumbnailKey) ? originalUrl : s3.GetPreSignedURL(new GetPreSignedUrlRequest
        {
            BucketName = s3BucketName,
            Key = thumbnailKey,
            Expires = DateTime.UtcNow.AddMinutes(30)
        });

        return new
        {
            photoId = item["PhotoId"].S,
            fileName = item.GetValueOrDefault("FileName")?.S ?? "photo.jpg",
            caption = item.GetValueOrDefault("Caption")?.S ?? "",
            status,
            createdAt = item.GetValueOrDefault("CreatedAt")?.S ?? "",
            originalUrl,
            thumbnailUrl
        };
    }).OrderByDescending(p => p.createdAt).ToList();

    return Results.Ok(photos);
}).RequireAuthorization();



app.MapPost("/api/photos/upload-url", async (UploadRequest req, ClaimsPrincipal user, IAmazonDynamoDB dynamo, IAmazonS3 s3) =>
{
    var userId = GetUserId(user);
    var photoId = Guid.NewGuid().ToString("N");
    var safeName = Path.GetFileName(string.IsNullOrWhiteSpace(req.FileName) ? "image.jpg" : req.FileName);
    var s3Key = $"uploads/{userId}/{photoId}/{safeName}";

    await dynamo.PutItemAsync(new PutItemRequest
    {
        TableName = dynamoTableName,
        Item = new Dictionary<string, AttributeValue>
        {
            ["UserId"] = new AttributeValue { S = userId },
            ["PhotoId"] = new AttributeValue { S = photoId },
            ["FileName"] = new AttributeValue { S = safeName },
            ["Caption"] = new AttributeValue { S = req.Caption ?? "" },
            ["OriginalKey"] = new AttributeValue { S = s3Key },
            ["Status"] = new AttributeValue { S = "UPLOADED" },
            ["CreatedAt"] = new AttributeValue { S = DateTime.UtcNow.ToString("O") }
        }
    });

    var uploadUrl = s3.GetPreSignedURL(new GetPreSignedUrlRequest
    {
        BucketName = s3BucketName,
        Key = s3Key,
        Verb = HttpVerb.PUT,
        ContentType = string.IsNullOrWhiteSpace(req.ContentType) ? "image/jpeg" : req.ContentType,
        Expires = DateTime.UtcNow.AddMinutes(10)
    });

    return Results.Ok(new { photoId, uploadUrl, s3Key });
}).RequireAuthorization();




app.MapDelete("/api/photos/{photoId}", async (string photoId, ClaimsPrincipal user, IAmazonDynamoDB dynamo, IAmazonS3 s3) =>
{
    var userId = GetUserId(user);

    var getRes = await dynamo.GetItemAsync(new GetItemRequest
    {
        TableName = dynamoTableName,
        Key = new Dictionary<string, AttributeValue>
        {
            ["UserId"] = new AttributeValue { S = userId },
            ["PhotoId"] = new AttributeValue { S = photoId }
        }
    });

    if (getRes.Item != null && getRes.Item.Count > 0)
    {
        if (getRes.Item.TryGetValue("OriginalKey", out var orig) && !string.IsNullOrEmpty(orig.S))
            await s3.DeleteObjectAsync(s3BucketName, orig.S);

        if (getRes.Item.TryGetValue("ThumbnailKey", out var thumb) && !string.IsNullOrEmpty(thumb.S))
            await s3.DeleteObjectAsync(s3BucketName, thumb.S);

        await dynamo.DeleteItemAsync(new DeleteItemRequest
        {
            TableName = dynamoTableName,
            Key = new Dictionary<string, AttributeValue>
            {
                ["UserId"] = new AttributeValue { S = userId },
                ["PhotoId"] = new AttributeValue { S = photoId }
            }
        });
    }

    return Results.NoContent();
}).RequireAuthorization();

app.Run();

public record UploadRequest(string FileName, string ContentType, string? Caption);