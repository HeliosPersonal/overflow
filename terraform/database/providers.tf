# ====================================================================================
# OVERFLOW - DATABASES AND ROLES
# ====================================================================================
# A separate root with its own state, applied by hand. CI does not run it: it needs the
# PostgreSQL superuser and a loopback port-forward. See README.md.
# ====================================================================================

terraform {
  # Write-only arguments and ephemeral variables.
  required_version = ">= 1.11"

  backend "azurerm" {
    resource_group_name  = "rg-helios-tfstate"
    storage_account_name = "stheliosinfrastate"
    container_name       = "tfstate"
    key                  = "overflow-postgresql.tfstate"
    use_azuread_auth     = true
  }

  required_providers {
    postgresql = {
      source  = "cyrilgdn/postgresql"
      version = "1.27.0"
    }
  }
}

provider "postgresql" {
  host            = "127.0.0.1"
  port            = var.port
  database        = "postgres"
  username        = "postgres"
  password        = var.admin_password
  sslmode         = "disable"
  connect_timeout = 10
}
