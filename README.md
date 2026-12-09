# Multi-Cloud Photo Vault (AWS + GCP + Microsoft Entra ID)

A production-grade, serverless **Multi-Cloud Photo Management Application** built with **.NET 8 (C#)**, **Terraform**, and **GitHub Actions**. The platform demonstrates seamless cross-cloud integration across **Amazon Web Services (AWS)**, **Google Cloud Platform (GCP)**, **Microsoft Entra ID**, and **Google Analytics 4**.

---

## Live Deployment Endpoints

* **Frontend Web Application (Google Cloud Storage):**  
  `https://storage.googleapis.com/multicloud-vault-web-a2216ab9/index.html`
* **Backend REST API (Google Cloud Run):**  
  `https://multicloud-vault-api-hosunmzb6q-ew.a.run.app`
* **Health Check Endpoint:**  
  `https://multicloud-vault-api-hosunmzb6q-ew.a.run.app/health`

---

## Multi-Cloud Architecture

The system distributes workloads across three major cloud providers to leverage best-in-class managed services while maintaining strict security boundaries:

```text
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

---

## Technology Stack & Cloud Responsibilities

| Layer / Capability | Provider | Service / Technology | Role in System |
| :--- | :--- | :--- | :--- |
| **Identity & Access (IAM)** | **Microsoft Azure** | Microsoft Entra ID (MSAL v2) | OAuth 2.0 / OIDC authentication (`loginRedirect`) & JWT token issuance |
| **Frontend Hosting** | **Google Cloud** | Cloud Storage (GCS) | Serves the single-page HTML/JS client application |
| **Backend Compute** | **Google Cloud** | Cloud Run (Docker / .NET 8) | Stateless C# Minimal API handling authorization, pre-signed URLs, and gallery queries |
| **Object Storage** | **AWS** | Amazon S3 | Private storage for full-resolution uploads (`uploads/`) and resized thumbnails (`thumbnails/`) |
| **Event-Driven Compute** | **AWS** | AWS Lambda (.NET 8) | Triggered by `s3:ObjectCreated:*` to resize images via `SixLabors.ImageSharp` |
| **NoSQL Database** | **AWS** | Amazon DynamoDB | Stores photo captions, S3 keys, timestamps, and processing states (`UPLOADED` / `PROCESSED`) |
| **Observability & Analytics** | **Google** | Google Analytics 4 (GA4) | Tracks page views, `entra_login_success`, and `upload_photo` events in real time |
| **Infrastructure as Code** | **HashiCorp** | Terraform | Provisions all AWS and GCP resources declaratively |
| **CI/CD Automation** | **GitHub** | GitHub Actions (OIDC) | Passwordless authentication to AWS & GCP, builds .NET binaries, deploys infra & containers |

---

## Repository Structure

```text
multicloud-photo-vault/
├── .github/
│   └── workflows/
│       └── deploy.yml              # End-to-end CI/CD pipeline (OIDC -> Terraform -> Build -> Deploy)
├── infra/
│   ├── aws/                        # Terraform configuration for S3, DynamoDB, IAM, and Lambda
│   └── gcp/                        # Terraform configuration for GCS, Artifact Registry, and Cloud Run
├── src/
│   ├── BackendApi/                 # .NET 8 Web API (Dockerfile, Program.cs, BackendApi.csproj)
│   ├── Frontend/
│   │   └── index.html              # SPA Frontend with MSAL Redirect Auth & GA4 telemetry
│   └── ThumbnailLambda/            # .NET 8 AWS Lambda function for S3 image resizing
└── README.md
```

---

## End-to-End Request Flow

1. **Authentication:** The user signs in on the GCP-hosted frontend using **Microsoft Entra ID** via the MSAL redirect flow, obtaining an access token scoped to the backend API.
2. **Pre-Signed Upload Initialization:** When uploading a photo, the frontend sends metadata (`fileName`, `contentType`, `caption`) to **Google Cloud Run** (`POST /api/photos/upload-url`). The API creates a metadata record in **Amazon DynamoDB** with status `UPLOADED` and returns a time-limited **AWS S3 Pre-Signed PUT URL**.
3. **Direct Cloud Storage Transfer:** The browser uploads the binary image directly to the private **Amazon S3** bucket under `uploads/{userId}/{photoId}/{fileName}`, offloading bandwidth from the API server.
4. **Serverless Thumbnail Generation:** S3 automatically invokes **AWS Lambda** (`PhotoThumbnailProcessor`). The C# function downloads the image, resizes it to a maximum dimension of `320x320` pixels using `ImageSharp`, writes it to `thumbnails/{userId}/{photoId}.jpg`, and updates the DynamoDB item status to **`PROCESSED`**.
5. **Gallery Display & Deletion:** Refreshing the gallery fetches time-limited pre-signed GET URLs from Cloud Run for both thumbnails and full-size images. Deleting a photo removes both S3 objects and the DynamoDB metadata record atomically.

---

## CI/CD Pipeline (GitHub Actions + OIDC)

Every push to `main` triggers `.github/workflows/deploy.yml`:
* **Keyless Cloud Authentication:** Uses OpenID Connect (OIDC) federation to assume IAM roles in AWS and Service Accounts in GCP without storing static cloud credentials.
* **Build & Package:** Compiles the .NET 8 Backend API container image and packages the `ThumbnailLambda` deployment artifact (`lambda.zip`).
* **Provision & Deploy:** Applies Terraform infrastructure changes across AWS and GCP, pushes the Docker image to Google Artifact Registry, updates Cloud Run, injects runtime configuration (`__ENTRA_CLIENT_ID__`, `__API_BASE_URL__`, `__GA_MEASUREMENT_ID__`) into `index.html`, and publishes it to Google Cloud Storage.

---

## Resource Cleanup

To tear down all provisioned cloud resources on AWS and Google Cloud after evaluation:

```bash
cd infra/aws && terraform destroy -auto-approve
cd ../gcp && terraform destroy -auto-approve
```