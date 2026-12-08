terraform {
  required_version = ">= 1.9.0"

  required_providers {
    google = {
      source  = "hashicorp/google"
      version = "~> 6.0"
    }
    random = {
      source  = "hashicorp/random"
      version = "~> 3.6"
    }
  }

  backend "gcs" {
    bucket = "tfstate-gcp-multicloud-vault-2026"
    prefix = "multicloud-vault/gcp"
  }
}

provider "google" {
  project = var.gcp_project_id
  region  = "europe-west1"
}