# Security Policy

## Reporting a Vulnerability

If you discover a security vulnerability in this repository (such as credential leaks, local save bypasses, native bridge vulnerabilities, or unsafe input handling), please **do not** open a public GitHub issue.

Instead, report it privately to the repository maintainers via GitHub Security Advisories (**Security > Advisories > Report a vulnerability**) with:

- A clear description of the issue and affected files/platforms
- Steps to reproduce or a minimal proof of concept
- Any suggested remediation if known

## Secrets Hygiene

This repository intentionally excludes all production secrets:
- `Assets/_Project/Resources/AppSecrets.json`
- Firebase configuration files (`google-services.json`, `GoogleService-Info.plist`, `google-services-desktop.json`, `google-services.xml`)
- Android keystores, Apple provisioning profiles, and IAP tangle keys

If you accidentally commit a secret in a fork or PR, rotate the affected credential immediately and remove it from commit history.
