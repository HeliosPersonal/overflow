#!/usr/bin/env bash
# Runs this root against a disposable PostgreSQL 18 container with local state. Needs Docker,
# Terraform, psql and jq. It never touches the cluster or the Azure state.
#   1. Adoption: run db-roles.sh's SQL, import, and check that nothing in the catalog changes.
#   2. New cluster: the databases exist, owned by postgres, as the main root leaves them. Adopt
#      them, create the rest, and compare with the scripted result.
set -euo pipefail

ROOT=$(cd "$(dirname "$0")" && pwd)
SCRIPT=$ROOT/../../k8s/scripts/db-roles.sh
PORT=${TEST_PG_PORT:-55432}
CONTAINER=overflow-db-roles-test-$$
WORK=$(mktemp -d)
trap 'docker rm -f "$CONTAINER" >/dev/null 2>&1 || true; rm -rf "$WORK"' EXIT

ADMIN_PASSWORD=$(openssl rand -hex 24)
STAGING_PASSWORD=$(openssl rand -hex 32)
PRODUCTION_PASSWORD=$(openssl rand -hex 32)
export TF_VAR_admin_password=$ADMIN_PASSWORD TF_VAR_port=$PORT TF_IN_AUTOMATION=1

fail() { echo "FAIL: $*" >&2; exit 1; }

sql() { # sql <user> <password> <database> [psql args...]
    local user=$1 password=$2 database=$3; shift 3
    PGPASSWORD=$password psql -X -q -At -v ON_ERROR_STOP=1 -h 127.0.0.1 -p "$PORT" -U "$user" -d "$database" "$@"
}
admin() { sql postgres "$ADMIN_PASSWORD" "$@"; }

start_postgres() {
    docker rm -f "$CONTAINER" >/dev/null 2>&1 || true
    POSTGRES_PASSWORD=$ADMIN_PASSWORD docker run -d --name "$CONTAINER" -e POSTGRES_PASSWORD \
        -p "127.0.0.1:$PORT:5432" postgres:18 >/dev/null
    for _ in $(seq 60); do
        admin postgres -c 'select 1' >/dev/null 2>&1 && return
        sleep 1
    done
    fail "PostgreSQL did not start"
}

create_databases() {
    local database
    for database in staging_{profiles,stats,chats,estimations} production_{profiles,stats,chats,estimations} shared_chat_models; do
        admin postgres -c "create database $database"
    done
}

workspace() { # a copy of the root with local state instead of the Azure backend
    mkdir "$WORK/$1"
    cp "$ROOT"/*.tf "$ROOT/.terraform.lock.hcl" "$WORK/$1/"
    printf 'terraform {\n  backend "local" {}\n}\n' > "$WORK/$1/backend_override.tf"
    cd "$WORK/$1"
    terraform init -input=false >/dev/null
}

catalog() { # everything this root is responsible for
    admin postgres <<'SQL'
select 'role', rolname, rolsuper, rolinherit, rolcreaterole, rolcreatedb, rolcanlogin, rolreplication, rolbypassrls, rolconnlimit, coalesce(rolvaliduntil::text, 'infinity'), rolconfig from pg_roles where rolname like 'overflow%' order by 2;
select 'member', m.rolname, g.rolname, a.admin_option, a.inherit_option, a.set_option from pg_auth_members a join pg_roles m on m.oid = a.member join pg_roles g on g.oid = a.roleid where m.rolname like 'overflow%' order by 2, 3;
select 'database', datname, pg_get_userbyid(datdba), datacl, pg_encoding_to_char(encoding), datcollate from pg_database where datname ~ '^(staging|production|shared)_' order by 2;
select 'setting', d.datname, r.rolname, s.setconfig from pg_db_role_setting s join pg_database d on d.oid = s.setdatabase join pg_roles r on r.oid = s.setrole order by 2, 3;
SQL
    admin shared_chat_models -c "select 'default', pg_get_userbyid(defaclrole), defaclobjtype, defaclacl from pg_default_acl order by 3"
}
password_hashes() { admin postgres -c "select rolname, rolpassword from pg_authid where rolname like 'overflow%' order by 1"; }

no_secrets_in() {
    local file
    for file in "$@"; do
        if unzip -p "$file" 2>/dev/null | grep -qaF -e "$ADMIN_PASSWORD" -e "$STAGING_PASSWORD" -e "$PRODUCTION_PASSWORD" \
            || grep -qaF -e "$ADMIN_PASSWORD" -e "$STAGING_PASSWORD" -e "$PRODUCTION_PASSWORD" "$file"; then
            fail "a password is in ${file##*/}"
        fi
    done
}

no_changes() {
    terraform plan -no-color -input=false -detailed-exitcode -out=again.tfplan >again.txt || { cat again.txt; fail "a second plan has changes"; }
}

echo "== adoption"
start_postgres
create_databases
for environment in staging production; do
    password=$STAGING_PASSWORD
    [ "$environment" = production ] && password=$PRODUCTION_PASSWORD
    { printf "\\\\set role_password '%s'\n" "$password"; bash "$SCRIPT" "$environment" apply --print; } | admin postgres -o /dev/null
done
catalog > "$WORK/scripted.txt"
password_hashes > "$WORK/hashes-before.txt"

workspace adopt
terraform plan -no-color -input=false -var adopt_roles=true -var adopt_databases=true -out=adopt.tfplan >plan.txt || { cat plan.txt; fail "plan"; }
grep '^Plan:' plan.txt
terraform show -json adopt.tfplan > plan.json
jq -e '[.resource_changes[] | select(.change.actions | index("delete"))] | length == 0' plan.json >/dev/null || fail "the plan deletes or replaces"
jq -e '[.resource_changes[] | select(.change.importing)] | length == 12' plan.json >/dev/null || fail "expected 12 imports"
terraform apply -input=false adopt.tfplan >apply.txt || { cat apply.txt; fail "apply"; }
catalog > "$WORK/adopted.txt"
password_hashes > "$WORK/hashes-after.txt"
diff "$WORK/scripted.txt" "$WORK/adopted.txt" || fail "adoption changed the catalog"
cmp -s "$WORK/hashes-before.txt" "$WORK/hashes-after.txt" || fail "adoption changed a password"
no_changes
no_secrets_in adopt.tfplan again.tfplan terraform.tfstate

echo "== new cluster"
start_postgres
create_databases
workspace fresh
export TF_VAR_role_passwords="{\"staging\":\"$STAGING_PASSWORD\",\"production\":\"$PRODUCTION_PASSWORD\"}"
export TF_VAR_role_password_versions='{"staging":"1","production":"1"}'
terraform plan -no-color -input=false -var adopt_databases=true -out=fresh.tfplan >plan.txt || { cat plan.txt; fail "plan"; }
grep '^Plan:' plan.txt
terraform apply -input=false fresh.tfplan >apply.txt || { cat apply.txt; fail "apply"; }
catalog > "$WORK/fresh.txt"
diff "$WORK/scripted.txt" "$WORK/fresh.txt" || fail "a new cluster differs from the scripted one"
no_changes
no_secrets_in fresh.tfplan again.tfplan terraform.tfstate

sql overflow_staging "$STAGING_PASSWORD" staging_profiles -c 'create table own (id serial primary key)'
sql overflow_staging "$STAGING_PASSWORD" shared_chat_models -c 'create table shared_model (id serial primary key)'
sql overflow_production "$PRODUCTION_PASSWORD" shared_chat_models -c 'insert into shared_model default values'
if sql overflow_staging "$STAGING_PASSWORD" production_profiles -c 'select 1' >/dev/null 2>&1; then
    fail "staging can connect to a production database"
fi

# Leaving the versions out afterwards keeps the passwords.
password_hashes > "$WORK/hashes-before.txt"
unset TF_VAR_role_passwords TF_VAR_role_password_versions
terraform apply -input=false -auto-approve >apply.txt || { cat apply.txt; fail "apply without passwords"; }
password_hashes > "$WORK/hashes-after.txt"
cmp -s "$WORK/hashes-before.txt" "$WORK/hashes-after.txt" || fail "a password changed"
no_changes

echo "PASS"
