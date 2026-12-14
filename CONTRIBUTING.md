# Contributing to ZenFish

Thank you for your interest in contributing to **ZenFish**!

## Getting Started

1. Ensure you have **Unity `6000.4.3f1`** installed.
2. Fork the repository and create a feature branch from `main`.
3. Never commit secrets, local `AppSecrets.json`, `google-services.json`, `GoogleService-Info.plist`, keystores, or personal paths.

## Code & Asset Guidelines

- Follow existing C# conventions and keep scripts organized under `Assets/_Project/Scripts/<Feature>/`.
- Do not modify `.unity` scene or `.prefab` files unintentionally; keep diffs minimal and focused.
- Run EditMode tests via **Window > General > Test Runner** before submitting a pull request.
- Update relevant documentation under `docs/` if you change an existing subsystem.

## Licensing & Contributor Agreement

By submitting a pull request to this repository, you agree that:

1. Your contribution is your original work (or you have the right to submit it) and is licensed under the project's **GNU Affero General Public License v3.0 (AGPL-3.0)** with Section 7 Additional Permissions as stated in [`LICENSE`](LICENSE).
2. You grant the project maintainers a non-exclusive, worldwide, royalty-free, irrevocable license to use, modify, sublicense, and distribute your contribution under both AGPL-3.0 and commercial/app-store distribution terms (such as Apple App Store and Google Play Store) where required to ship official builds.
