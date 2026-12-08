resource "random_id" "suffix" {
  byte_length = 4
}

# 1. Private S3 Bucket لتخزين الصور والمصغرات
resource "aws_s3_bucket" "photos_bucket" {
  bucket        = "multicloud-photovault-${random_id.suffix.hex}"
  force_destroy = true
}

resource "aws_s3_bucket_public_access_block" "photos_block_public" {
  bucket                  = aws_s3_bucket.photos_bucket.id
  block_public_acls       = true
  block_public_policy     = true
  ignore_public_acls      = true
  restrict_public_buckets = true
}

resource "aws_s3_bucket_cors_configuration" "photos_cors" {
  bucket = aws_s3_bucket.photos_bucket.id

  cors_rule {
    allowed_headers = ["*"]
    allowed_methods = ["GET", "PUT", "POST", "HEAD"]
    allowed_origins = ["*"]
    expose_headers  = ["ETag"]
    max_age_seconds = 3600
  }
}

# 2. جدول DynamoDB لحفظ بيانات الصور
resource "aws_dynamodb_table" "photos_table" {
  name         = "MultiCloudPhotoVaultMetadata"
  billing_mode = "PAY_PER_REQUEST"
  hash_key     = "UserId"
  range_key    = "PhotoId"

  attribute {
    name = "UserId"
    type = "S"
  }

  attribute {
    name = "PhotoId"
    type = "S"
  }
}

# 3. صلاحيات ودالة AWS Lambda التي تعمل تلقائياً عند رفع صورة
resource "aws_iam_role" "lambda_exec_role" {
  name = "photovault-lambda-role-${random_id.suffix.hex}"

  assume_role_policy = jsonencode({
    Version = "2012-10-17"
    Statement = [{
      Action    = "sts:AssumeRole"
      Effect    = "Allow"
      Principal = { Service = "lambda.amazonaws.com" }
    }]
  })
}

resource "aws_iam_role_policy" "lambda_policy" {
  name = "photovault-lambda-policy"
  role = aws_iam_role.lambda_exec_role.id

  policy = jsonencode({
    Version = "2012-10-17"
    Statement = [
      {
        Effect   = "Allow"
        Action   = ["logs:CreateLogGroup", "logs:CreateLogStream", "logs:PutLogEvents"]
        Resource = "arn:aws:logs:*:*:*"
      },
      {
        Effect   = "Allow"
        Action   = ["s3:GetObject", "s3:PutObject"]
        Resource = "${aws_s3_bucket.photos_bucket.arn}/*"
      },
      {
        Effect   = "Allow"
        Action   = ["dynamodb:UpdateItem", "dynamodb:GetItem"]
        Resource = aws_dynamodb_table.photos_table.arn
      }
    ]
  })
}

resource "aws_lambda_function" "thumbnail_processor" {
  function_name    = "PhotoThumbnailProcessor-${random_id.suffix.hex}"
  role             = aws_iam_role.lambda_exec_role.arn
  handler          = "ThumbnailLambda::ThumbnailLambda.Function::FunctionHandler"
  runtime          = "dotnet8"
  timeout          = 30
  memory_size      = 512
  filename         = "${path.module}/../../src/ThumbnailLambda/lambda.zip"
  source_code_hash = filebase64sha256("${path.module}/../../src/ThumbnailLambda/lambda.zip")

  environment {
    variables = {
      TABLE_NAME = aws_dynamodb_table.photos_table.name
    }
  }
}

resource "aws_lambda_permission" "allow_s3_trigger" {
  statement_id  = "AllowExecutionFromS3Bucket"
  action        = "lambda:InvokeFunction"
  function_name = aws_lambda_function.thumbnail_processor.function_name
  principal     = "s3.amazonaws.com"
  source_arn    = aws_s3_bucket.photos_bucket.arn
}

resource "aws_s3_bucket_notification" "bucket_notification" {
  bucket = aws_s3_bucket.photos_bucket.id

  lambda_function {
    lambda_function_arn = aws_lambda_function.thumbnail_processor.arn
    events              = ["s3:ObjectCreated:*"]
    filter_prefix       = "uploads/"
  }

  depends_on = [aws_lambda_permission.allow_s3_trigger]
}

# 4. جسر الربط مع Google Cloud (صلاحيات محدودة على S3 و DynamoDB فقط)
resource "aws_iam_user" "gcp_bridge_user" {
  name = "gcp-cloudrun-bridge-${random_id.suffix.hex}"
}

resource "aws_iam_user_policy" "gcp_bridge_policy" {
  name = "gcp-bridge-s3-dynamodb"
  user = aws_iam_user.gcp_bridge_user.name

  policy = jsonencode({
    Version = "2012-10-17"
    Statement = [
      {
        Effect   = "Allow"
        Action   = ["s3:GetObject", "s3:PutObject", "s3:DeleteObject"]
        Resource = "${aws_s3_bucket.photos_bucket.arn}/*"
      },
      {
        Effect   = "Allow"
        Action   = ["dynamodb:PutItem", "dynamodb:GetItem", "dynamodb:Query", "dynamodb:DeleteItem", "dynamodb:UpdateItem"]
        Resource = aws_dynamodb_table.photos_table.arn
      }
    ]
  })
}

resource "aws_iam_access_key" "gcp_bridge_key" {
  user = aws_iam_user.gcp_bridge_user.name
}