# Overflow databases and roles

A separate Terraform root for the PostgreSQL side of Overflow: the roles `overflow_staging`,
`overflow_production` and `overflow_models`, their nine databases, and the grants described in
[k8s/README.md, "Database roles"](../../k8s/README.md#database-roles). State is
`tfstate/overflow-postgresql.tfstate`.

## Why CI does not apply it

It connects to PostgreSQL as the superuser. The CI job applies the main root on every push to
`development` and `main`, and keeping this root out of it means a push never changes roles or
database ownership. The self-hosted runner could reach PostgreSQL through the same port-forward.

## Connect

You need Terraform 1.11 or later, `psql`, `kubectl` for the cluster, and Azure access to the state.

In one terminal:

```bash
kubectl port-forward -n infra-production svc/postgres 15432:5432
```

In another, in this directory, enter the PostgreSQL superuser password (`PG_PASSWORD` in Infisical
`/infra`). It is not echoed, and Terraform stores it neither in state nor in a saved plan.

```bash
read -rs TF_VAR_admin_password && export TF_VAR_admin_password
```

```bash
terraform init
```

## First apply on the current cluster: import

The script has already created everything here, so import it:

```bash
terraform plan -var adopt_roles=true -var adopt_databases=true -out=tfplan
```

Expect **12 to import, 13 to add, 0 to change, 0 to destroy**. The additions are grants, default
privileges and the role setting. Terraform cannot import those, so it runs their SQL again, which
changes nothing. Stop if the plan changes or destroys anything.

```bash
terraform apply tfplan
```

Role passwords are not touched, so no service needs a restart. Later runs need no `adopt_*` variable.

## New cluster

Create the role passwords (`openssl rand -hex 32`), store them in Infisical and set the connection
strings in `/app/connections` as described in k8s/README.md. Then pass them to Terraform:

```bash
export TF_VAR_role_passwords='{"staging":"...","production":"..."}'
export TF_VAR_role_password_versions='{"staging":"1","production":"1"}'
```

Plan with `-var adopt_databases=true` if the main root has already created the databases (CI does
this), and without it on an empty server. Restart the deployments after the apply.

The script is not needed: the databases are empty, so the services create their tables as the right
role. If `postgres` has already created tables in them, run the script to hand those over.

## Passwords

A role's password is set only when its environment is listed in `role_password_versions`. To rotate
one, change it in Infisical, pass the new value with a higher version, and restart the deployments.
Terraform uses write-only arguments, so no password reaches state or a saved plan. Terraform cannot
detect a password changed elsewhere.

## Keep in mind

- **The script stays** for handing over existing objects and for rollback. After
  `db-roles.sh <env> rollback`, do not apply this root: it would hand the databases back to the role.
- **After a database reset**, apply this root and restart the four deployments.
- **A new database** goes in `main.tf` here, in `db-roles.sh` and in the main root's `data.tf`.
- **Not checked by a plan:** the per-database `SET role` in `shared_chat_models`. To check it, run
  `\drds` in `psql` as `postgres`; both environment roles must show `role=overflow_models`.

## Test

`./test.sh` runs both paths against a disposable PostgreSQL 18 container with local state. Set
`TEST_PG_PORT` if port 55432 is taken.
