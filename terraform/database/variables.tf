variable "port" {
  description = "Loopback port forwarded to the PostgreSQL instance."
  type        = number
  default     = 15432
}

variable "admin_password" {
  description = "PostgreSQL administrator password. Never stored in state or in a plan."
  type        = string
  sensitive   = true
  ephemeral   = true
}

variable "role_passwords" {
  description = "Login role passwords by environment, for example {\"staging\":\"...\"}. Needed only for environments listed in role_password_versions. Never stored in state or in a plan."
  type        = map(string)
  default     = {}
  sensitive   = true
  ephemeral   = true

  # Letters and digits only: the value also goes into a connection string, where ';' and quotes break it.
  validation {
    condition     = alltrue([for password in values(var.role_passwords) : can(regex("^[A-Za-z0-9]{32,}$", password))])
    error_message = "Each password must be at least 32 letters and digits, for example: openssl rand -hex 32."
  }
}

variable "role_password_versions" {
  description = "Set an environment's version to make Terraform set that role's password, and increase it to rotate. An environment that is not listed keeps the password it has."
  type        = map(string)
  default     = {}
}

variable "adopt_roles" {
  description = "Import the three roles instead of creating them. For the first apply on a cluster where k8s/scripts/db-roles.sh has run."
  type        = bool
  default     = false
}

variable "adopt_databases" {
  description = "Import the nine databases instead of creating them. For the first apply on a cluster where they exist, including a new one where the main root has already created them."
  type        = bool
  default     = false
}
