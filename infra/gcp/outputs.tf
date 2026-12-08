output "backend_api_url" {
  value = google_cloud_run_v2_service.backend_api.uri
}

output "frontend_bucket_name" {
  value = google_storage_bucket.frontend_bucket.name
}

output "frontend_url" {
  value = "https://storage.googleapis.com/${google_storage_bucket.frontend_bucket.name}/index.html"
}

output "artifact_registry_repo" {
  value = "europe-west1-docker.pkg.dev/${var.gcp_project_id}/${google_artifact_registry_repository.repo.repository_id}"
}