terraform {
  required_version = ">= 1.5.0"

  required_providers {
    azurerm = {
      source  = "hashicorp/azurerm"
      version = "~> 4.0"
    }
  }

  # Remote state in an Azure Storage blob. The storage account is created by terraform/bootstrap/
  # (outside this configuration, so Terraform never manages its own state storage).
  # resource_group_name, storage_account_name and container_name are partial configuration: they come
  # from backend.hcl (gitignored, see backend.hcl.example) via `terraform init -backend-config=backend.hcl`.
  backend "azurerm" {
    key              = "propertymaster.tfstate"
    use_azuread_auth = true # sign in with `az login`; needs "Storage Blob Data Contributor" on the account
  }
}

provider "azurerm" {
  features {}
  subscription_id = var.subscription_id
}
