# ====================================================================================
# OVERFLOW PROJECT - PROJECT-SPECIFIC INFRASTRUCTURE
# ====================================================================================
# Creates Overflow's own resources inside the shared infrastructure-helios services:
#
#   PostgreSQL    → 9 databases (staging + production × 4 services, plus 1 shared model catalog)
#   RabbitMQ      → 2 vhosts (overflow-staging, overflow-production)
#   TLS Secret    → copies cloudflare-origin cert to apps-staging / apps-production
#   ConfigMaps    → Keycloak and OpenTelemetry settings in apps-staging / apps-production
#
# pg_password is supplied via TF_VAR_pg_password in CI/CD and via terraform.secret.tfvars
# locally. It is used to create databases and is written to no Kubernetes object.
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
# Non-secret settings only. Pods mount this via envFrom.
#
# Never put a connection string or password here. Services read connection strings from Infisical
# (/app/connections). The database roles they connect as are set up by k8s/scripts/db-roles.sh.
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
