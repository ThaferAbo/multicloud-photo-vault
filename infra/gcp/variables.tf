variable "gcp_project_id" {
  type    = string
  default = "multicloud-vault-2026"
}

variable "container_image" {
  type    = string
  default = "us-docker.pkg.dev/cloudrun/container/hello"
}

variable "aws_region" {
  type    = string
  default = "eu-central-1"
}

variable "aws_s3_bucket" {
  type = string
}

variable "aws_dynamodb_table" {
  type = string
}

variable "aws_access_key_id" {
  type      = string
  sensitive = true
}

variable "aws_secret_access_key" {
  type      = string
  sensitive = true
}

variable "entra_tenant_id" {
  type = string
}

variable "entra_client_id" {
  type = string
}