# Desplegar tu propio relay

El relay es un servidor ASP.NET pequeño (~50-100 MB de RAM). Cualquier servidor Linux x64 con un
dominio apuntando a él sirve. Caddy se pone delante para el HTTPS automático.

```
Internet ──443──> Caddy (HTTPS, Let's Encrypt) ──> 127.0.0.1:5080  dressup-relay (systemd)
```

- `dressup-relay.service`: corre el relay como el usuario sin privilegios `dressup` desde `/opt/dressup-relay`.
- `Caddyfile`: va en `/etc/caddy/Caddyfile`. Cambia el dominio por el tuyo. Usa `admin off`, así que los cambios se aplican con `systemctl restart caddy`.
- Firewall: abre solo los puertos 80 y 443 (además de SSH).

## Instalar / actualizar

```bash
dotnet publish Relay -c Release -r linux-x64 --self-contained true -o out
tar --force-local -czf relay.tgz -C out .   # Windows no guarda el permiso de ejecución: por eso el chmod de abajo
scp relay.tgz <tu-servidor>:/tmp/
ssh <tu-servidor> 'sudo tar xzf /tmp/relay.tgz -C /opt/dressup-relay && sudo chown -R root:dressup /opt/dressup-relay && sudo chmod 755 /opt/dressup-relay/DressUpWFriends.Relay && sudo systemctl restart dressup-relay'
```

La primera vez, crea antes el usuario y el servicio:

```bash
sudo useradd --system --no-create-home --shell /usr/sbin/nologin dressup
sudo mkdir -p /opt/dressup-relay
sudo install -m 644 dressup-relay.service /etc/systemd/system/
sudo systemctl daemon-reload && sudo systemctl enable --now dressup-relay
```

## Comprobar

```bash
systemctl status dressup-relay caddy
curl https://<tu-dominio>/health
dotnet run tools/smoke.cs -- https://<tu-dominio>   # prueba completa: pairing, mensaje y archivo
```
