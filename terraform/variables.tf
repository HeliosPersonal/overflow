# ====================================================================================
# OVERFLOW PROJECT - VARIABLES
# ====================================================================================
# Non-sensitive values go in terraform.tfvars (committed to git).
# Sensitive values go in terraform.secret.tfvars (gitignored).
# ====================================================================================

# ====================================================================================
# GENERAL
# ====================================================================================

variable "kubeconfig_path" {
  type        = string
  default     = "~/.kube/config"
  description = "Path to kubeconfig for k3s cluster"
}

# ====================================================================================
# POSTGRESQL CREDENTIALS
# ====================================================================================
# Terraform uses the admin password only to create databases. Services connect with their
# own roles, whose passwords live in Infisical (see k8s/scripts/db-roles.sh).

variable "pg_password" {
  type        = string
  sensitive   = true
  description = "PostgreSQL admin password (same as set in infrastructure-helios)"
}
