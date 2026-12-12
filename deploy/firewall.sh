#!/usr/bin/env bash
# Kursvia VM firewall (operations.md OPS-003). Run as root after Docker is up; idempotent.
# Installed at /opt/kursvia/deploy/firewall.sh and run at boot by kursvia-firewall.service.
#
#  1. The published ports (web 8080, content 8081) accept connections only from the NPM reverse proxy. The apps
#     trust X-Forwarded-* from whoever connects, so nothing else may reach them directly.
#  2. Containers may reach the internet (SMTP, image pulls) but, on the LAN, only SQL Server and ClamAV (plus DNS on
#     the router). A compromised container cannot reach the Proxmox host, the NAS or the owner's other services.
#  3. The VM itself may open new connections into the LAN only for DNS. SSH in from the LAN still works (replies).
set -euo pipefail

PROXY="192.168.0.200"
WEB_PORT="8080"
CONTENT_PORT="8081"
SQL_HOST="192.168.0.110"
SQL_PORT="1433"
CLAMAV_HOST="192.168.0.200"
CLAMAV_PORT="3310"
DNS_HOST="192.168.0.1"
DOCKER_NETS="172.30.0.0/16"   # docker daemon.json default-address-pools; container networks come from here only
PRIVATE_RANGES=(10.0.0.0/8 172.16.0.0/12 192.168.0.0/16 169.254.0.0/16 100.64.0.0/10 127.0.0.0/8 224.0.0.0/4 240.0.0.0/4)

chain() { iptables -N "$1" 2>/dev/null || iptables -F "$1"; }
hook() { local where="$1"; shift; iptables -C "$where" "$@" 2>/dev/null || iptables -I "$where" 1 "$@"; }

# 1. Inbound to published ports: only the proxy.
chain KURSVIA-IN
iptables -A KURSVIA-IN -s "$PROXY" -j RETURN
iptables -A KURSVIA-IN -j DROP
for port in "$WEB_PORT" "$CONTENT_PORT"; do
  hook DOCKER-USER -p tcp -m conntrack --ctorigdstport "$port" --ctdir ORIGINAL -j KURSVIA-IN
done

# 2. Forwarded traffic started by containers.
chain KURSVIA-EGRESS
iptables -A KURSVIA-EGRESS -m conntrack --ctstate ESTABLISHED,RELATED -j RETURN
iptables -A KURSVIA-EGRESS -d "$DOCKER_NETS" -j RETURN                       # between containers: Docker's own rules decide
iptables -A KURSVIA-EGRESS -p tcp -d "$SQL_HOST" --dport "$SQL_PORT" -j RETURN
iptables -A KURSVIA-EGRESS -p tcp -d "$CLAMAV_HOST" --dport "$CLAMAV_PORT" -j RETURN
iptables -A KURSVIA-EGRESS -p udp -d "$DNS_HOST" --dport 53 -j RETURN
iptables -A KURSVIA-EGRESS -p tcp -d "$DNS_HOST" --dport 53 -j RETURN
for range in "${PRIVATE_RANGES[@]}"; do
  iptables -A KURSVIA-EGRESS -d "$range" -j DROP
done
iptables -A KURSVIA-EGRESS -j RETURN                                           # the internet
hook DOCKER-USER -s "$DOCKER_NETS" -j KURSVIA-EGRESS

# Containers talking to the VM itself arrive in INPUT, not DOCKER-USER: keep replies, drop the rest.
chain KURSVIA-CONTAINER-TO-HOST
iptables -A KURSVIA-CONTAINER-TO-HOST -m conntrack --ctstate ESTABLISHED,RELATED -j ACCEPT
iptables -A KURSVIA-CONTAINER-TO-HOST -j DROP
hook INPUT -s "$DOCKER_NETS" -j KURSVIA-CONTAINER-TO-HOST

# 3. Connections the VM itself opens towards the LAN: DNS only. Replies to inbound SSH stay allowed.
chain KURSVIA-HOST-OUT
iptables -A KURSVIA-HOST-OUT -m conntrack --ctstate ESTABLISHED,RELATED -j RETURN
iptables -A KURSVIA-HOST-OUT -o lo -j RETURN
iptables -A KURSVIA-HOST-OUT -p udp -d "$DNS_HOST" --dport 53 -j RETURN
iptables -A KURSVIA-HOST-OUT -p tcp -d "$DNS_HOST" --dport 53 -j RETURN
iptables -A KURSVIA-HOST-OUT -d 192.168.0.0/16 -j DROP
iptables -A KURSVIA-HOST-OUT -d 10.0.0.0/8 -j DROP
iptables -A KURSVIA-HOST-OUT -d 169.254.0.0/16 -j DROP
iptables -A KURSVIA-HOST-OUT -j RETURN
hook OUTPUT -j KURSVIA-HOST-OUT

echo "Kursvia firewall: ports $WEB_PORT/$CONTENT_PORT only from $PROXY; containers reach the LAN only at $SQL_HOST:$SQL_PORT and $CLAMAV_HOST:$CLAMAV_PORT; the VM opens LAN connections only for DNS."
echo "IPv6: Docker networks here have no IPv6; keep it that way."
