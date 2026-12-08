resource "random_id" "gcp_suffix" {
  byte_length = 4
}

# 1. تفعيل الخدمات السحابية المطلوبة في Google Cloud
resource "google_project_service" "apis" {
  for_each = toset([
    "run.googleapis.com",
    "secretmanager.googleapis.com",
    "artifactregistry.googleapis.com",
    "iam.googleapis.com"
  ])
  service            = each.key
  disable_on_destroy = false
}

# 2. مستودع صور Docker لـ Cloud Run
resource "google_artifact_registry_repository" "repo" {
  location      = "europe-west1"
  repository_id = "photovault-repo"
  format        = "DOCKER"
  depends_on    = [google_project_service.apis]
}

# 3. حساب خدمة مخصص لـ Cloud Run بصلاحية قراءة الأسرار فقط
resource "google_service_account" "cloudrun_sa" {
  account_id   = "photovault-api-sa"
  display_name = "PhotoVault Cloud Run Service Account"
}

# 4. تخزين مفاتيح الربط في Google Secret Manager (لا أسرار في الكود)
locals {
  secrets = {
    "aws-access-key-id"     = var.aws_access_key_id
    "aws-secret-access-key" = var.aws_secret_access_key
    "aws-s3-bucket"         = var.aws_s3_bucket
    "aws-dynamodb-table"    = var.aws_dynamodb_table
    "entra-tenant-id"       = var.entra_tenant_id
    "entra-client-id"       = var.entra_client_id
  }
}

resource "google_secret_manager_secret" "vault_secrets" {
  for_each  = local.secrets
  secret_id = each.key

  replication {
    auto {}
  }

  depends_on = [google_project_service.apis]
}

resource "google_secret_manager_secret_version" "vault_secret_versions" {
  for_each    = local.secrets
  secret      = google_secret_manager_secret.vault_secrets[each.key].id
  secret_data = each.value
}

resource "google_secret_manager_secret_iam_member" "sa_secret_access" {
  for_each  = local.secrets
  secret_id = google_secret_manager_secret.vault_secrets[each.key].secret_id
  role      = "roles/secretmanager.secretAccessor"
  member    = "serviceAccount:${google_service_account.cloudrun_sa.email}"
}

# 5. خدمة Backend API على Cloud Run (تتقلص للصفر عند عدم الاستخدام)
resource "google_cloud_run_v2_service" "backend_api" {
  name     = "multicloud-vault-api"
  location = "europe-west1"
  ingress  = "INGRESS_TRAFFIC_ALL"

  template {
    service_account = google_service_account.cloudrun_sa.email

    scaling {
      min_instance_count = 0
      max_instance_count = 2
    }

    containers {
      image = var.container_image

      env {
        name  = "AWS_REGION"
        value = var.aws_region
      }

      dynamic "env" {
        for_each = {
          AWS_ACCESS_KEY_ID     = "aws-access-key-id"
          AWS_SECRET_ACCESS_KEY = "aws-secret-access-key"
          AWS_S3_BUCKET         = "aws-s3-bucket"
          AWS_DYNAMODB_TABLE    = "aws-dynamodb-table"
          ENTRA_TENANT_ID       = "entra-tenant-id"
          ENTRA_CLIENT_ID       = "entra-client-id"
        }
        content {
          name = env.key
          value_source {
            secret_key_ref {
              secret  = google_secret_manager_secret.vault_secrets[env.value].secret_id
              version = "latest"
            }
          }
        }
      }
    }
  }

  depends_on = [
    google_secret_manager_secret_version.vault_secret_versions,
    google_secret_manager_secret_iam_member.sa_secret_access
  ]
}

resource "google_cloud_run_v2_service_iam_member" "public_invoker" {
  name     = google_cloud_run_v2_service.backend_api.name
  location = google_cloud_run_v2_service.backend_api.location
  role     = "roles/run.invoker"
  member   = "allUsers"
}

# 6. استضافة الواجهة الأمامية (Web Interface) على Cloud Storage
resource "google_storage_bucket" "frontend_bucket" {
  name                        = "multicloud-vault-web-${random_id.gcp_suffix.hex}"
  location                    = "EUROPE-WEST1"
  force_destroy               = true
  uniform_bucket_level_access = true

  website {
    main_page_suffix = "index.html"
    not_found_page   = "index.html"
  }
}

resource "google_storage_bucket_iam_member" "frontend_public_read" {
  bucket = google_storage_bucket.frontend_bucket.name
  role   = "roles/storage.objectViewer"
  member = "allUsers"
}