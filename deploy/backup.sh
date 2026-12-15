#!/bin/bash
# Nightly backup of EVERY database (master + one per company) and uploads, prod and UAT; keeps 14 days.
# Files: /opt/hrms-backups/db-<database>-<stamp>.dump  (restore one company without touching others);
#        UAT: db-uat-<database>-<stamp>.dump, uploads-uat-*, media-uat-*
# Install with:
#   (crontab -l 2>/dev/null; echo "30 2 * * * /opt/hrms/deploy/backup.sh >> /var/log/hrms-backup.log 2>&1") | crontab -
set -euo pipefail
cd "$(dirname "$0")"
source .env

DEST=/opt/hrms-backups
STAMP=$(date +%Y%m%d-%H%M%S)
mkdir -p "$DEST"

DATABASES=$(docker compose exec -T db psql -U "$POSTGRES_USER" -d postgres -Atc \
  "SELECT datname FROM pg_database WHERE NOT datistemplate AND datname <> 'postgres' ORDER BY 1" </dev/null)

for DB in $DATABASES; do
  docker compose exec -T db pg_dump -U "$POSTGRES_USER" -d "$DB" -Fc </dev/null > "$DEST/db-$DB-$STAMP.dump"
done
docker compose exec -T app tar -czf - -C /app/api/wwwroot uploads </dev/null > "$DEST/uploads-$STAMP.tar.gz"
# Class story photos / videos (the media volume; may be missing on releases before stories)
docker compose exec -T app sh -c '[ -d /app/api/media ] && tar -czf - -C /app/api media || true' </dev/null > "$DEST/media-$STAMP.tar.gz"

echo "$(date) backup ok: $STAMP ($(echo $DATABASES | wc -w) databases: $(echo $DATABASES))"

# ── UAT (separate stack in /opt/hrms-uat) ──
# UAT has databases with the same names as prod, so its files carry a "uat-" prefix.
# Never fatal: auto-deploy skips a prod release when this script fails, and UAT must not block prod.
UAT_DIR=/opt/hrms-uat/deploy
if [ -f "$UAT_DIR/.env.uat" ]; then
  (
    set +e
    cd "$UAT_DIR" || exit 0
    UAT=(docker compose -f docker-compose.uat.yml --env-file .env.uat)
    UAT_DBS=$("${UAT[@]}" exec -T db sh -c 'psql -U "$POSTGRES_USER" -d postgres -Atc "SELECT datname FROM pg_database WHERE NOT datistemplate AND datname <> '"'"'postgres'"'"' ORDER BY 1"' </dev/null)
    [ -n "$UAT_DBS" ] || { echo "$(date) WARNING: UAT backup skipped (UAT database not reachable)"; exit 0; }
    FAILED=""
    for DB in $UAT_DBS; do
      "${UAT[@]}" exec -T db sh -c "pg_dump -U \"\$POSTGRES_USER\" -d $DB -Fc" </dev/null > "$DEST/db-uat-$DB-$STAMP.dump" \
        || { FAILED="$FAILED $DB"; rm -f "$DEST/db-uat-$DB-$STAMP.dump"; }
    done
    "${UAT[@]}" exec -T app tar -czf - -C /app/api/wwwroot uploads </dev/null > "$DEST/uploads-uat-$STAMP.tar.gz" \
      || rm -f "$DEST/uploads-uat-$STAMP.tar.gz"
    "${UAT[@]}" exec -T app sh -c '[ -d /app/api/media ] && tar -czf - -C /app/api media || true' </dev/null > "$DEST/media-uat-$STAMP.tar.gz" \
      || rm -f "$DEST/media-uat-$STAMP.tar.gz"
    if [ -n "$FAILED" ]; then echo "$(date) WARNING: UAT backup failed for:$FAILED"
    else echo "$(date) UAT backup ok: $STAMP ($(echo $UAT_DBS | wc -w) databases: $(echo $UAT_DBS))"; fi
  ) || echo "$(date) WARNING: UAT backup failed"
fi

find "$DEST" -type f -mtime +14 -delete
