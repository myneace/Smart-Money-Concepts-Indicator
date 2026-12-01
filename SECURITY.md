# Security Policy

## Supported Versions

| Version | Supported |
|---|---|
| Latest (`master`) | ✅ |
| Older releases | ❌ — please upgrade |

## Reporting a Vulnerability

If you discover a security vulnerability, **do not open a public issue**. Instead, please report it privately via GitHub's [Security Advisories](../../security/advisories/new) page (or email the maintainer directly if that is not available).

Please include:

- A description of the vulnerability
- Steps to reproduce
- Potential impact
- Any suggested mitigations

You will receive a response within **7 days**. We appreciate responsible disclosure.

## Security Notes for Users

- **No network connections:** This indicator runs purely locally inside Quantower and does not open any outbound network connections or transmit any data.
- **No disk persistence:** All market structure, swing profile, and zone state is held in memory only; no credentials or user data are written to disk.
- **Footprint data:** The indicator implements `IVolumeAnalysisIndicator` (`IsRequirePriceLevelsCalculation => true`) to read per-price buy/sell volume directly from Quantower's local volume analysis feed.
