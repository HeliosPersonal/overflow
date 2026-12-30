# Adoption of roles made by k8s/scripts/db-roles.sh and databases made by the main root.
# Without the adopt_* variables these blocks import nothing and everything is created.
# Only roles and databases can be imported. Grants, default privileges and the role setting are
# "created" on the first apply, which repeats SQL that is already in effect.

import {
  for_each = var.adopt_roles ? toset(["overflow_models"]) : toset([])
  to       = postgresql_role.models
  id       = each.key
}

import {
  for_each = var.adopt_roles ? local.environments : toset([])
  to       = postgresql_role.environment[each.key]
  id       = "overflow_${each.key}"
}

import {
  for_each = var.adopt_databases ? local.environment_databases : {}
  to       = postgresql_database.environment[each.key]
  id       = each.key
}

import {
  for_each = var.adopt_databases ? toset([local.models_database]) : toset([])
  to       = postgresql_database.models
  id       = each.key
}
