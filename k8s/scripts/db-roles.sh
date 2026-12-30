#!/usr/bin/env bash
# Moves Overflow's databases from the PostgreSQL superuser to a least-privilege role per environment.
#
#   db-roles.sh <staging|production> apply      create the role and hand it the environment's databases
#   db-roles.sh <staging|production> rollback   hand the environment's databases back to postgres
#   db-roles.sh <staging|production> apply --print   print the SQL only (no password, nothing is run)
#
# Safe to run again. Run it again after switching the connection strings, and after a database reset
# or after Terraform creates a new database. Procedure: k8s/README.md, "Database roles".
#
# apply reads the role password from OVERFLOW_DB_PASSWORD, or prompts for it. The password goes to psql
# on stdin only, so it never appears in a process list or in this script's output.
set -euo pipefail

usage() { echo "usage: $0 <staging|production> <apply|rollback> [--print]" >&2; exit 2; }

[ $# -ge 2 ] || usage
ENVIRONMENT=$1
ACTION=$2
PRINT=${3:-}
case "$ENVIRONMENT" in staging|production) ;; *) usage ;; esac
case "$ACTION" in apply|rollback) ;; *) usage ;; esac
case "$PRINT" in ''|--print) ;; *) usage ;; esac

ROLE="overflow_${ENVIRONMENT}"
MODELS_ROLE="overflow_models"
MODELS_DB="shared_chat_models"
DATABASES=("${ENVIRONMENT}_profiles" "${ENVIRONMENT}_stats" "${ENVIRONMENT}_chats" "${ENVIRONMENT}_estimations")

# Changes the owner of everything in the current database that someone else owns, so a second run locks nothing. REASSIGN OWNED cannot be used: PostgreSQL
# refuses it for the bootstrap superuser. Extension members stay with their extension.
reassign_sql() {
    local owner=$1 public_owner=$2
    cat <<SQL
SET lock_timeout = '5s';
SELECT set_config('overflow.owner', '${owner}', false), set_config('overflow.public_owner', '${public_owner}', false);
DO \$do\$
DECLARE
    owner_name text := current_setting('overflow.owner');
    statement text;
BEGIN
    FOR statement IN
        WITH schemas AS (
            SELECT n.oid, n.nspname, n.nspowner
            FROM pg_namespace n
            WHERE n.nspname !~ '^pg_' AND n.nspname <> 'information_schema'
              AND NOT EXISTS (SELECT 1 FROM pg_depend d WHERE d.classid = 'pg_namespace'::regclass AND d.objid = n.oid AND d.deptype = 'e')
        )
        SELECT format('ALTER SCHEMA %I OWNER TO %I', s.nspname,
                      CASE WHEN s.nspname = 'public' THEN current_setting('overflow.public_owner') ELSE owner_name END)
        FROM schemas s
        WHERE pg_get_userbyid(s.nspowner) <> CASE WHEN s.nspname = 'public' THEN current_setting('overflow.public_owner') ELSE owner_name END
        UNION ALL
        SELECT format('ALTER %s %s OWNER TO %I',
                      CASE c.relkind WHEN 'v' THEN 'VIEW' WHEN 'm' THEN 'MATERIALIZED VIEW' WHEN 'S' THEN 'SEQUENCE'
                                     WHEN 'f' THEN 'FOREIGN TABLE' ELSE 'TABLE' END,
                      c.oid::regclass, owner_name)
        FROM pg_class c JOIN schemas s ON s.oid = c.relnamespace
        WHERE c.relkind IN ('r', 'p', 'v', 'm', 'S', 'f') AND pg_get_userbyid(c.relowner) <> owner_name
          -- A sequence owned by a column (serial, identity) follows its table.
          AND NOT EXISTS (SELECT 1 FROM pg_depend d WHERE d.classid = 'pg_class'::regclass AND d.objid = c.oid
                          AND (d.deptype = 'e' OR (c.relkind = 'S' AND d.deptype IN ('a', 'i'))))
        UNION ALL
        SELECT format('ALTER ROUTINE %s OWNER TO %I', p.oid::regprocedure, owner_name)
        FROM pg_proc p JOIN schemas s ON s.oid = p.pronamespace
        WHERE pg_get_userbyid(p.proowner) <> owner_name
          AND NOT EXISTS (SELECT 1 FROM pg_depend d WHERE d.classid = 'pg_proc'::regclass AND d.objid = p.oid AND d.deptype IN ('e', 'i'))
        UNION ALL
        SELECT format('ALTER TYPE %s OWNER TO %I', t.oid::regtype, owner_name)
        FROM pg_type t JOIN schemas s ON s.oid = t.typnamespace
        WHERE pg_get_userbyid(t.typowner) <> owner_name
          AND (t.typtype IN ('e', 'd', 'r')
               OR (t.typtype = 'c' AND EXISTS (SELECT 1 FROM pg_class c WHERE c.oid = t.typrelid AND c.relkind = 'c')))
          AND NOT EXISTS (SELECT 1 FROM pg_depend d WHERE d.classid = 'pg_type'::regclass AND d.objid = t.oid AND d.deptype = 'e')
    LOOP
        EXECUTE statement;
    END LOOP;
END
\$do\$;
SQL
}

apply_sql() {
    cat <<SQL
-- Keep the password out of the server log.
SET log_statement = 'none';
SET log_min_error_statement = 'panic';
SET log_min_duration_statement = -1;

SELECT format('CREATE ROLE %I NOLOGIN', r) FROM unnest(ARRAY['${ROLE}', '${MODELS_ROLE}']) r
WHERE NOT EXISTS (SELECT 1 FROM pg_roles WHERE rolname = r) \\gexec
ALTER ROLE ${ROLE} LOGIN NOSUPERUSER NOCREATEDB NOCREATEROLE NOREPLICATION NOBYPASSRLS PASSWORD :'role_password';
GRANT ${MODELS_ROLE} TO ${ROLE};
SQL
    local db
    for db in "${DATABASES[@]}"; do
        cat <<SQL

ALTER DATABASE ${db} OWNER TO ${ROLE};
REVOKE CONNECT, TEMPORARY ON DATABASE ${db} FROM PUBLIC;
\\connect ${db}
$(reassign_sql "$ROLE" "$ROLE")
SQL
    done
    # The model catalog is shared: the group owns it, and each environment's role acts as the group there,
    # so tables added by a later migration are usable by both environments.
    cat <<SQL

ALTER DATABASE ${MODELS_DB} OWNER TO ${MODELS_ROLE};
REVOKE CONNECT, TEMPORARY ON DATABASE ${MODELS_DB} FROM PUBLIC;
ALTER ROLE ${ROLE} IN DATABASE ${MODELS_DB} SET role = '${MODELS_ROLE}';
\\connect ${MODELS_DB}
$(reassign_sql "$MODELS_ROLE" "$MODELS_ROLE")
-- While one environment still connects as postgres, what its migrations create stays usable by the other.
ALTER DEFAULT PRIVILEGES FOR ROLE postgres IN SCHEMA public GRANT ALL ON TABLES TO ${MODELS_ROLE};
ALTER DEFAULT PRIVILEGES FOR ROLE postgres IN SCHEMA public GRANT ALL ON SEQUENCES TO ${MODELS_ROLE};
SQL
}

# The shared model catalog is left as it is: the other environment may already depend on it,
# and the superuser can use it whoever owns it. The roles are left in place for the same reason.
rollback_sql() {
    local db
    for db in "${DATABASES[@]}"; do
        cat <<SQL

\\connect ${db}
$(reassign_sql postgres pg_database_owner)
ALTER DATABASE ${db} OWNER TO postgres;
GRANT CONNECT, TEMPORARY ON DATABASE ${db} TO PUBLIC;
SQL
    done
}

if [ "$PRINT" = "--print" ]; then
    "${ACTION}_sql"
    exit 0
fi

PASSWORD_LINE=''
if [ "$ACTION" = apply ]; then
    PASSWORD=${OVERFLOW_DB_PASSWORD:-}
    if [ -z "$PASSWORD" ]; then
        read -rsp "Password for ${ROLE}: " PASSWORD
        echo
    fi
    # Letters and digits only: the value also goes into a connection string, where ';' and quotes break it.
    if ! [[ $PASSWORD =~ ^[A-Za-z0-9]{32,}$ ]]; then
        echo "The password must be at least 32 letters and digits, for example: openssl rand -hex 32" >&2
        exit 1
    fi
    PASSWORD_LINE="\\set role_password '${PASSWORD}'"
fi

echo "Cluster context: $(kubectl config current-context)"
read -rp "Type '${ENVIRONMENT}' to ${ACTION} database roles: " CONFIRM
[ "$CONFIRM" = "$ENVIRONMENT" ] || { echo "Aborted." >&2; exit 1; }

POD=$(kubectl get pod -n infra-production -l app.kubernetes.io/name=postgresql -o jsonpath='{.items[0].metadata.name}')

# The superuser password is read inside the pod, from the variables the Bitnami image sets.
{
    printf '%s\n' "$PASSWORD_LINE"
    "${ACTION}_sql"
} | kubectl exec -i -n infra-production "$POD" -c postgresql -- bash -c \
    'PGPASSWORD="${POSTGRES_PASSWORD:-$(cat "$POSTGRES_PASSWORD_FILE")}" exec psql -X -q -o /dev/null -U postgres -d postgres -v ON_ERROR_STOP=1'

echo "Done: ${ACTION} ${ENVIRONMENT}."
