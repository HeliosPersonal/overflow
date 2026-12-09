# ====================================================================================
# OVERFLOW PROJECT - PROJECT-SPECIFIC INFRASTRUCTURE
# ====================================================================================
# Creates Overflow's own resources inside the shared infrastructure-helios services:
#
#   PostgreSQL    → 9 databases (staging + production × 4 services, plus 1 shared model catalog)
#   RabbitMQ      → 2 vhosts (overflow-staging, overflow-production)
#   TLS Secret    → copies cloudflare-origin cert to apps-staging / apps-production
#   ConfigMaps    → Connection strings injected into apps-staging / apps-production
#
# Credentials (pg_password, rabbit_password) are supplied via
# TF_VAR_* env vars in CI/CD and via terraform.secret.tfvars locally.
# ====================================================================================


# ====================================================================================
# CLOUDFLARE ORIGIN CERTIFICATE — copy to app namespaces
# ====================================================================================
# infrastructure-helios creates the cloudflare-origin TLS secret in infra-production.
# NGINX requires TLS secrets in the same namespace as the Ingress, so we copy it here.
# Cloudflare Full (Strict) mode: Cloudflare validates the origin cert on every request.
# ====================================================================================

data "kubernetes_secret_v1" "cloudflare_origin" {
  metadata {
    name      = "cloudflare-origin"
    namespace = local.namespace_infra
  }
}

resource "kubernetes_secret_v1" "cloudflare_origin_staging" {
  metadata {
    name      = "cloudflare-origin"
    namespace = local.namespace_staging
    labels = {
      app        = "overflow"
      managed-by = "terraform"
    }
  }

  type = "kubernetes.io/tls"

  data = {
    "tls.crt" = data.kubernetes_secret_v1.cloudflare_origin.data["tls.crt"]
    "tls.key" = data.kubernetes_secret_v1.cloudflare_origin.data["tls.key"]
  }
}

resource "kubernetes_secret_v1" "cloudflare_origin_production" {
  metadata {
    name      = "cloudflare-origin"
    namespace = local.namespace_production
    labels = {
      app        = "overflow"
      managed-by = "terraform"
    }
  }

  type = "kubernetes.io/tls"

  data = {
    "tls.crt" = data.kubernetes_secret_v1.cloudflare_origin.data["tls.crt"]
    "tls.key" = data.kubernetes_secret_v1.cloudflare_origin.data["tls.key"]
  }
}


# ====================================================================================
# POSTGRESQL - CREATE DATABASES
# ====================================================================================
# Uses null_resource + local-exec so the init job only re-runs when the list of
# databases or the postgres host/password actually changes (content-addressed trigger).
# The kubectl run command is idempotent: CREATE DATABASE IF NOT EXISTS equivalent.
# ====================================================================================

resource "null_resource" "create_postgres_databases" {
  triggers = {
    databases = join(",", sort(concat(
      values(local.pg_staging_dbs),
      values(local.pg_production_dbs),
      values(local.pg_shared_dbs)
    )))
    host            = local.postgres_host
    pw_hash         = sha256(var.pg_password)
    kubeconfig_path = var.kubeconfig_path
  }

  provisioner "local-exec" {
    command = <<-SH
      set -e
      export KUBECONFIG='${var.kubeconfig_path}'

      # Find the running postgres pod in infra-production
      PG_POD=$(kubectl get pod -n ${local.namespace_infra} \
        -l app.kubernetes.io/name=postgresql \
        -o jsonpath='{.items[0].metadata.name}')

      echo ">>> Using postgres pod: $PG_POD"

      for DB in ${join(" ", concat(values(local.pg_staging_dbs), values(local.pg_production_dbs), values(local.pg_shared_dbs)))}; do
        echo ">>> Ensuring database: $DB"
        kubectl exec -n ${local.namespace_infra} "$PG_POD" \
          -- bash -c "PGPASSWORD='${var.pg_password}' psql -U postgres -tc \
            \"SELECT 1 FROM pg_database WHERE datname='$DB'\" \
            | grep -q 1 || PGPASSWORD='${var.pg_password}' psql -U postgres \
            -c \"CREATE DATABASE \\\"$DB\\\"\""
      done

      echo ">>> Done."
    SH
  }
}

# ====================================================================================
# CONFIGMAP - STAGING (apps-staging)
# ====================================================================================
# Injects all infrastructure connection strings into the apps-staging namespace.
# Keys use ASP.NET Core env-var hierarchy convention (__ = : separator).
# Keys use SCREAMING_SNAKE_CASE to match Infisical naming convention, e.g.:
#   CONNECTION_STRINGS__CHAT_DB  → IConfiguration["CONNECTION_STRINGS:CHAT_DB"]
#   (.NET config is case-insensitive, so this maps to ConnectionStrings:ChatDb)
# Exception: ConnectionStrings__modelsDb (see the note next to it in each ConfigMap).
#
# Pods mount this via envFrom so all keys become environment variables at startup.
# Infisical secrets loaded later at runtime take precedence if they set the same key.
# ====================================================================================

resource "kubernetes_config_map_v1" "overflow_config_staging" {
  metadata {
    name      = "overflow-infra-config"
    namespace = local.namespace_staging
    labels = {
      app         = "overflow"
      environment = "staging"
      managed-by  = "terraform"
    }
  }

  data = {
    # --- PostgreSQL connection strings (one per service database) ---
    "CONNECTION_STRINGS__PROFILE_DB"    = "${local.postgres_connection_string};Database=${local.pg_staging_dbs.profile};Password=${var.pg_password}"
    "CONNECTION_STRINGS__STAT_DB"       = "${local.postgres_connection_string};Database=${local.pg_staging_dbs.stats};Password=${var.pg_password}"
    "CONNECTION_STRINGS__CHAT_DB"       = "${local.postgres_connection_string};Database=${local.pg_staging_dbs.chat};Password=${var.pg_password}"
    "CONNECTION_STRINGS__ESTIMATION_DB" = "${local.postgres_connection_string};Database=${local.pg_staging_dbs.estimation};Password=${var.pg_password}"

    # Shared model catalog DB. Its key differs from the other DB keys on purpose: ConfigMap env vars
    # use the plain env-var provider (no Infisical key conversion), so this must be ConnectionStrings__modelsDb
    # to be read as GetConnectionString("modelsDb"). Infisical can still override it with CONNECTION_STRINGS__MODELS_DB.
    "ConnectionStrings__modelsDb" = "${local.postgres_connection_string};Database=${local.pg_shared_dbs.models};Password=${var.pg_password}"

    # --- RabbitMQ (overflow-staging vhost) ---
    "CONNECTION_STRINGS__MESSAGING" = "amqp://admin:${var.rabbit_password}@${local.rabbitmq_host}:${local.rabbitmq_amqp_port}/${local.rabbitmq_vhost_staging}"

    # --- Keycloak ---
    "KEYCLOAK_OPTIONS__URL"      = local.keycloak_internal_url
    "KEYCLOAK_OPTIONS__REALM"    = "overflow-staging"
    "KEYCLOAK_OPTIONS__AUDIENCE" = "overflow-staging"

    # --- OpenTelemetry ---
    "EnvironmentVariables__Values__OTEL_EXPORTER_OTLP_ENDPOINT" = local.otlp_http_endpoint
    "EnvironmentVariables__Values__OTEL_EXPORTER_OTLP_PROTOCOL" = "http/protobuf"
  }

  depends_on = [
    null_resource.create_postgres_databases,
  ]
}


# ====================================================================================
# CONFIGMAP - PRODUCTION (apps-production)
# ====================================================================================

resource "kubernetes_config_map_v1" "overflow_config_production" {
  metadata {
    name      = "overflow-infra-config"
    namespace = local.namespace_production
    labels = {
      app         = "overflow"
      environment = "production"
      managed-by  = "terraform"
    }
  }

  data = {
    # --- PostgreSQL ---
    "CONNECTION_STRINGS__PROFILE_DB"    = "${local.postgres_connection_string};Database=${local.pg_production_dbs.profile};Password=${var.pg_password}"
    "CONNECTION_STRINGS__STAT_DB"       = "${local.postgres_connection_string};Database=${local.pg_production_dbs.stats};Password=${var.pg_password}"
    "CONNECTION_STRINGS__CHAT_DB"       = "${local.postgres_connection_string};Database=${local.pg_production_dbs.chat};Password=${var.pg_password}"
    "CONNECTION_STRINGS__ESTIMATION_DB" = "${local.postgres_connection_string};Database=${local.pg_production_dbs.estimation};Password=${var.pg_password}"

    # Shared model catalog DB. Its key differs from the other DB keys on purpose: ConfigMap env vars
    # use the plain env-var provider (no Infisical key conversion), so this must be ConnectionStrings__modelsDb
    # to be read as GetConnectionString("modelsDb"). Infisical can still override it with CONNECTION_STRINGS__MODELS_DB.
    "ConnectionStrings__modelsDb" = "${local.postgres_connection_string};Database=${local.pg_shared_dbs.models};Password=${var.pg_password}"

    # --- RabbitMQ (overflow-production vhost) ---
    "CONNECTION_STRINGS__MESSAGING" = "amqp://admin:${var.rabbit_password}@${local.rabbitmq_host}:${local.rabbitmq_amqp_port}/${local.rabbitmq_vhost_production}"

    # --- Keycloak ---
    "KEYCLOAK_OPTIONS__URL"      = local.keycloak_internal_url
    "KEYCLOAK_OPTIONS__REALM"    = "overflow"
    "KEYCLOAK_OPTIONS__AUDIENCE" = "overflow"

    # --- OpenTelemetry ---
    "EnvironmentVariables__Values__OTEL_EXPORTER_OTLP_ENDPOINT" = local.otlp_http_endpoint
    "EnvironmentVariables__Values__OTEL_EXPORTER_OTLP_PROTOCOL" = "http/protobuf"
  }

  depends_on = [
    null_resource.create_postgres_databases,
  ]
}
