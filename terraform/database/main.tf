# The same ownership and grants that k8s/scripts/db-roles.sh applies. Keep the two in step.
#
# Terraform owns the roles, the databases and their grants. It does not own what is inside a
# database: tables belong to the role that creates them, so on a new cluster they are right from
# the start. To hand over objects that postgres already owns, use the script.

locals {
  environments = toset(["staging", "production"])
  services     = ["profiles", "stats", "chats", "estimations"]

  # database name => environment
  environment_databases = merge([
    for environment in local.environments : {
      for service in local.services : "${environment}_${service}" => environment
    }
  ]...)

  models_database = "shared_chat_models"
}

# ------------------------------------------------------------------------------------
# Roles
# ------------------------------------------------------------------------------------

# Owns the shared model catalog. No login.
resource "postgresql_role" "models" {
  name  = "overflow_models"
  login = false

  lifecycle {
    prevent_destroy = true
  }
}

resource "postgresql_role" "environment" {
  for_each = local.environments

  name  = "overflow_${each.key}"
  login = true
  roles = [postgresql_role.models.name]

  password_wo         = contains(keys(var.role_password_versions), each.key) ? var.role_passwords[each.key] : null
  password_wo_version = lookup(var.role_password_versions, each.key, null)

  lifecycle {
    prevent_destroy = true
  }
}

# ------------------------------------------------------------------------------------
# Databases and their grants
# ------------------------------------------------------------------------------------

resource "postgresql_database" "environment" {
  for_each = local.environment_databases

  name  = each.key
  owner = postgresql_role.environment[each.value].name

  lifecycle {
    prevent_destroy = true
  }
}

resource "postgresql_database" "models" {
  name  = local.models_database
  owner = postgresql_role.models.name

  lifecycle {
    prevent_destroy = true
  }
}

# Only the owner, and members of the owner, may connect.
resource "postgresql_grant" "no_public_access" {
  for_each = toset(concat(keys(local.environment_databases), [local.models_database]))

  database    = each.key
  role        = "public"
  object_type = "database"
  privileges  = []

  depends_on = [postgresql_database.environment, postgresql_database.models]
}

# ------------------------------------------------------------------------------------
# Shared model catalog
# ------------------------------------------------------------------------------------

# Each environment's role acts as the group in the catalog, so a table added by a later
# migration is usable by both environments. The provider cannot set a parameter for one role
# in one database, so psql does it. A plan does not notice if the setting is changed by hand.
resource "terraform_data" "models_role_setting" {
  for_each = local.environments

  triggers_replace = [postgresql_role.environment[each.key].id, postgresql_database.models.id]

  provisioner "local-exec" {
    quiet   = true
    command = "psql -Xwq -v ON_ERROR_STOP=1 -c \"ALTER ROLE ${postgresql_role.environment[each.key].name} IN DATABASE ${postgresql_database.models.name} SET role = '${postgresql_role.models.name}'\""
    environment = {
      PGHOST     = "127.0.0.1"
      PGPORT     = tostring(var.port)
      PGDATABASE = "postgres"
      PGUSER     = "postgres"
      PGPASSWORD = var.admin_password
      PGSSLMODE  = "disable"
    }
  }
}

# What a migration run as postgres creates in the catalog stays usable by both environments.
resource "postgresql_default_privileges" "models_tables" {
  database    = postgresql_database.models.name
  schema      = "public"
  owner       = "postgres"
  role        = postgresql_role.models.name
  object_type = "table"
  privileges  = ["SELECT", "INSERT", "UPDATE", "DELETE", "TRUNCATE", "REFERENCES", "TRIGGER", "MAINTAIN"]
}

resource "postgresql_default_privileges" "models_sequences" {
  database    = postgresql_database.models.name
  schema      = "public"
  owner       = "postgres"
  role        = postgresql_role.models.name
  object_type = "sequence"
  privileges  = ["SELECT", "UPDATE", "USAGE"]

  # Both lock the owner role; one at a time.
  depends_on = [postgresql_default_privileges.models_tables]
}
