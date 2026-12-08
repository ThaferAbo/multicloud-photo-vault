using System.Net;
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using Amazon.Lambda.Core;
using Amazon.Lambda.S3Events;
using Amazon.S3;
using Amazon.S3.Model;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Formats.Jpeg;
using SixLabors.ImageSharp.Processing;

[assembly: LambdaSerializer(typeof(Amazon.Lambda.Serialization.SystemTextJson.DefaultLambdaJsonSerializer))]

namespace ThumbnailLambda;

public class Function
{
    private readonly IAmazonS3 _s3Client;
    private readonly IAmazonDynamoDB _dynamoClient;
    private readonly string _tableName;

    public Function()
    {
        _s3Client = new AmazonS3Client();
        _dynamoClient = new AmazonDynamoDBClient();
        _tableName = Environment.GetEnvironmentVariable("TABLE_NAME") ?? "MultiCloudPhotoVaultMetadata";
    }

    public async Task FunctionHandler(S3Event evnt, ILambdaContext context)
    {
        if (evnt?.Records == null) return;

        foreach (var record in evnt.Records)
        {
            var bucketName = record.S3.Bucket.Name;
            var objectKey = WebUtility.UrlDecode(record.S3.Object.Key.Replace('+', ' '));

            var parts = objectKey.Split('/', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 4 || parts[0] != "uploads")
            {
                context.Logger.LogInformation($"Skipping object key: {objectKey}");
                continue;
            }

            var userId = parts[1];
            var photoId = parts[2];
            var thumbnailKey = $"thumbnails/{userId}/{photoId}.jpg";

            try
            {
                context.Logger.LogInformation($"Processing {objectKey} -> {thumbnailKey}");

                using var getResponse = await _s3Client.GetObjectAsync(bucketName, objectKey);
                using var inputStream = getResponse.ResponseStream;
                using var image = await Image.LoadAsync(inputStream);

                image.Mutate(x => x.Resize(new ResizeOptions
                {
                    Mode = ResizeMode.Max,
                    Size = new Size(320, 320)
                }));

                using var outputStream = new MemoryStream();
                await image.SaveAsync(outputStream, new JpegEncoder { Quality = 80 });
                outputStream.Position = 0;

                await _s3Client.PutObjectAsync(new PutObjectRequest
                {
                    BucketName = bucketName,
                    Key = thumbnailKey,
                    InputStream = outputStream,
                    ContentType = "image/jpeg"
                });

                await _dynamoClient.UpdateItemAsync(new UpdateItemRequest
                {
                    TableName = _tableName,
                    Key = new Dictionary<string, AttributeValue>
                    {
                        ["UserId"] = new AttributeValue { S = userId },
                        ["PhotoId"] = new AttributeValue { S = photoId }
                    },
                    UpdateExpression = "SET ThumbnailKey = :tk, #st = :st, ProcessedAt = :pa",
                    ExpressionAttributeNames = new Dictionary<string, string>
                    {
                        ["#st"] = "Status"
                    },
                    ExpressionAttributeValues = new Dictionary<string, AttributeValue>
                    {
                        [":tk"] = new AttributeValue { S = thumbnailKey },
                        [":st"] = new AttributeValue { S = "PROCESSED" },
                        [":pa"] = new AttributeValue { S = DateTime.UtcNow.ToString("O") }
                    }
                });

                context.Logger.LogInformation($"Successfully processed PhotoId={photoId}");
            }
            catch (Exception ex)
            {
                context.Logger.LogError($"Error processing {objectKey}: {ex.Message}");
                throw;
            }
        }
    }
}
