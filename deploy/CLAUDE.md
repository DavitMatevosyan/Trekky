# Deploy

The root CLAUDE.md's rules apply here too. Everything in this folder is exposure (ADR-0037): a change here is a risky
TRK and needs an Opus review.

- Hosting (TRK-9, ADR-0015): the home machine behind Tailscale Funnel now; Azure Container Apps + Neon Postgres when
  SaaS starts (TRK-29). Setup, updates, backups and restores: `README.md`.
- The home host runs `main`. While promotions are paused (ADR-0032), Claude does not deploy to it; Davit asks when a
  one-off promotion and deploy should happen.
- Production data: ask Davit before anything destructive (ADR-0023). Change work items through the API, as a user or
  a bot (ADR-0036), not with SQL: only the API writes the activity log (root CLAUDE.md, "Activity log").
