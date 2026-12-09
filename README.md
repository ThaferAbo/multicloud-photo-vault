# Multi-Cloud Photo Vault (AWS + GCP + Microsoft Entra ID)

A production-grade, serverless **Multi-Cloud Photo Management Application** built with **.NET 8 (C#)**, **Terraform**, and **GitHub Actions**. The platform demonstrates seamless cross-cloud integration across **Amazon Web Services (AWS)**, **Google Cloud Platform (GCP)**, **Microsoft Entra ID**, and **Google Analytics 4**.

## Demo Video

* **Watch the Full Architecture & Live Demo (YouTube):** [https://youtu.be/CHgcSo35J90](https://youtu.be/CHgcSo35J90)

## Live Deployment Endpoints

* **Frontend Web Application (Google Cloud Storage):**
  `https://storage.googleapis.com/multicloud-vault-web-a2216ab9/index.html`
* **Backend REST API (Google Cloud Run):**
  `https://multicloud-vault-api-hosunmzb6q-ew.a.run.app`
* **Health Check Endpoint:**
  `https://multicloud-vault-api-hosunmzb6q-ew.a.run.app/health`

## Multi-Cloud Architecture

The system distributes workloads across multiple cloud providers to leverage best-in-class managed, scale-to-zero services while maintaining strict security boundaries:

```
+-----------------------------------------------------------------------------------+
|                                  Client Browser                                   |
|  - Hosted on Google Cloud Storage (Static SPA)                                    |
|  - Authenticates via MSAL.js Redirect Flow (Microsoft Entra ID)                   |
|  - Tracks user interactions via Google Analytics 4 (gtag.js)                      |
+---------+-----------------------------------+-------------------------------------+
          | 1. JWT Bearer Token               | 2. Direct Binary Upload (Pre-Signed URL)
          v                                   v
+-----------------------------------+   +-------------------------------------------+
|      Google Cloud Platform        |   |          Amazon Web Services (AWS)        |
|                                   |   |                                           |
|  [Cloud Run: .NET 8 Minimal API]  |   |  [Amazon S3 Bucket (Private)]             |
|   - Validates Entra ID JWT        |   |   - Stores original images in /uploads/   |
|   - Generates S3 Pre-Signed URLs  |   |   - Triggers S3 Event Notification        |
|   - Queries & Deletes Metadata    |   |                 |                         |
+-----------------+-----------------+   |                 v                         |
                  |                     |  [AWS Lambda (.NET 8 + ImageSharp)]       |
                  | 3. Read/Write       |   - Generates 320px JPEG thumbnails       |
                  +-------------------->|   - Saves output to /thumbnails/          |
                                        |   - Updates DynamoDB status -> PROCESSED  |
                                        |                 |                         |
                                        |                 v                         |
                                        |  [Amazon DynamoDB]                        |
                                        |   - Table: MultiCloudPhotoVaultMetadata   |
                                        |   - Keys: UserId (PK), PhotoId (SK)       |
                                        +-------------------------------------------+
```

### Why Each Component Runs on Its Chosen Cloud

| Layer / Capability | Provider | Service / Technology | Architectural Justification |
| :--- | :--- | :--- | :--- |
| **Identity & Access (IAM)** | **Microsoft Azure** | Microsoft Entra ID (MSAL v2) | Industry-standard OAuth 2.0 / OIDC identity provider issuing verifiable JWT tokens (`loginRedirect`). |
| **Frontend Hosting** | **Google Cloud** | Cloud Storage (GCS) | Zero-maintenance, low-latency static web hosting with near-zero cost for SPA assets. |
| **Backend Compute** | **Google Cloud** | Cloud Run (Docker / .NET 8) | Fully managed serverless containers that scale to zero when idle and securely inject secrets from Secret Manager. |
| **Secret Management** | **Google Cloud** | Google Secret Manager | Stores sensitive AWS credentials and Entra ID identifiers encrypted at rest and mounts them as environment variables via `secret_key_ref`. |
| **Object Storage** | **AWS** | Amazon S3 | Durable, private object storage with native pre-signed URL support for direct client uploads and event triggers. |
| **Event-Driven Compute** | **AWS** | AWS Lambda (.NET 8) | Native sub-second integration with S3 `ObjectCreated` events to generate 320px thumbnails asynchronously using `ImageSharp`. |
| **NoSQL Database** | **AWS** | Amazon DynamoDB | Serverless on-demand NoSQL store ideal for key-value photo metadata (`UserId` + `PhotoId`) within the AWS Always Free tier. |
| **Observability & Analytics** | **Google** | Google Analytics 4 (GA4) | Real-time telemetry tracking page views and custom events (`entra_login_success`, `upload_photo`). |

## Manually Created Resources & Justification

Per project requirements, all application infrastructure is provisioned via Terraform (`infra/aws` and `infra/gcp`). Only foundational bootstrap and external SaaS/identity resources that cannot be self-hosted inside the Terraform stacks were configured manually:

1. **Terraform Remote State Buckets (`tfstate-aws-...` on S3 & GCS State Bucket):** Bootstrapped prior to running Terraform so state files are stored remotely and securely rather than locally.
2. **GitHub OIDC Identity Providers & IAM Roles/Service Accounts:** Configured once in AWS IAM and GCP IAM to establish trust with `repo:ThaferAbo/multicloud-photo-vault`, enabling keyless CI/CD authentication without static secrets.
3. **Microsoft Entra ID App Registration:** Registered in the Azure Portal to configure SPA redirect URIs and generate the Tenant/Client IDs for OIDC authentication.
4. **Google Analytics 4 Property & Data Stream:** Created in the GA4 console to obtain the `G-` Measurement ID for frontend telemetry.
5. **Cloud Billing Budget Alerts ($5 USD):** Configured in AWS Budgets and Google Cloud Billing prior to deployment for cost governance.

## Repository Structure

```
multicloud-photo-vault/
├── .github/
│   └── workflows/
│       └── deploy.yml              # CI/CD pipeline (OIDC -> PR Plan / Main Deploy)
├── docs/
│   ├── aws-cost.png                # AWS $5 Budget Alert & $0.00 Actual Cost proof
│   └── gcp-cost.png                # GCP Monthly Budget Alert & ₺0.00 Net Cost proof
├── infra/
│   ├── aws/                        # Terraform stack for S3, DynamoDB, IAM, and Lambda
│   └── gcp/                        # Terraform stack for GCS, Artifact Registry, Secret Manager, Cloud Run
├── src/
│   ├── BackendApi/                 # .NET 8 Minimal Web API & Dockerfile
│   ├── Frontend/
│   │   └── index.html              # Static SPA with MSAL Redirect Auth & GA4 telemetry
│   └── ThumbnailLambda/            # .NET 8 AWS Lambda function for S3 image resizing
└── README.md
```

## How to Deploy

### Automated Deployment (GitHub Actions + OIDC)
* **Pull Requests:** Opening or updating a PR against `main` automatically runs validation checks and executes `terraform plan` across both AWS and GCP stacks.
* **Merge to `main`:** Merging into `main` triggers the full build and deployment pipeline: compiles the .NET 8 Lambda package, builds and pushes the Backend API Docker image to Google Artifact Registry, applies Terraform changes, injects runtime config into `index.html`, and deploys to GCS.

### Manual Local Deployment
1. **Provision AWS Infrastructure:**
   ```bash
   dotnet publish src/ThumbnailLambda/ThumbnailLambda.csproj -c Release -r linux-x64 --self-contained false -o src/ThumbnailLambda/publish
   cd infra/aws && terraform init && terraform apply
   ```
2. **Provision GCP Infrastructure:**
   ```bash
   cd ../gcp && terraform init && terraform apply
   ```
3. **Clean Up All Cloud Resources:**
   ```bash
   cd infra/aws && terraform destroy -auto-approve
   cd ../gcp && terraform destroy -auto-approve
   ```

## Cost Estimate & Actual Cost Proof

* **Estimated Monthly Cost:** **$0.00 – $0.50 USD** (all services use serverless, pay-per-use, or scale-to-zero pricing tiers well within AWS Free Tier and GCP Free Trial credits; no NAT Gateways, VMs, or managed Kubernetes clusters are used).
* **Budget Governance:** A **$5.00 USD** monthly budget alert was configured on both AWS and Google Cloud accounts prior to provisioning.
* **Actual Net Cost:** **$0.00 USD** across both providers.

### AWS Billing & $5.00 Budget Alert ($0.00 Actual Spend)
![AWS Budget and Actual Cost](docs/aws-cost.png)

### Google Cloud Billing & Budget Alert (₺0.00 Net Spend)
![GCP Budget and Actual Cost](docs/gcp-cost.png)

## Team Contributions

* **Thafer Abo Asaad** (Solo Developer — 100%): System architecture design, .NET 8 Backend API & AWS Lambda implementation, SPA frontend with Microsoft Entra ID & GA4 integration, Terraform IaC modules (AWS & GCP), GitHub Actions OIDC CI/CD pipelines, cost governance, documentation, and demo video.