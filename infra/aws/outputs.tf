output "aws_region" {
  value = "eu-central-1"
}

output "s3_bucket_name" {
  value = aws_s3_bucket.photos_bucket.id
}

output "dynamodb_table_name" {
  value = aws_dynamodb_table.photos_table.name
}

output "bridge_access_key_id" {
  value     = aws_iam_access_key.gcp_bridge_key.id
  sensitive = true
}

output "bridge_secret_access_key" {
  value     = aws_iam_access_key.gcp_bridge_key.secret
  sensitive = true
}