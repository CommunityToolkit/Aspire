# Traefik Go AppHost

This example mirrors the adjacent TypeScript AppHost and exercises the Traefik integration's exported API from Go.

With Go 1.26 or later and the Aspire CLI version pinned in `aspire.config.json`, run:

```shell
aspire restore --non-interactive
go test ./...
go vet ./...
aspire publish --list-steps --non-interactive
```
