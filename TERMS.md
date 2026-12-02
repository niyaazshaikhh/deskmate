# DeskMate Terms & Conditions (Draft)

<!-- Navigation: [Overview](README.md) · [File index](PROJECT_MAP.md) · [Canonical rules](DeskMate_Context.md) · [Active phase](DEVELOPMENT_GUIDE.md) -->
<!-- Project baseline: v0.1.0; Phase 3 — UI states and accessibility (Awaiting user review; mock-only); owner-locked C#/.NET 10 LTS + Avalonia 12.2 core. Phase 0 is complete; live_desktop.py remains a user-tested prototype only, not the production application. -->

> **Draft for product and UI review — not approved legal terms.** The maintainer's legal name, contact address, governing law, effective date, and jurisdiction-specific consumer terms are not yet supplied. Review this document with a qualified lawyer for every intended release region, and verify every privacy/security statement against the shipped build before publication.

## 1. Agreement and age requirement

These Terms & Conditions (“Terms”) apply when you install or use DeskMate. You may use DeskMate only if you are at least **18 years old**. When you select **I Accept** during setup, you confirm that you are at least 18 and agree to these Terms. If you do not agree or are under 18, select **Decline**; setup will close before DeskMate installs files, validates a provider API key, or requests operating-system permissions. DeskMate does not ask for your date of birth.

Accepting these Terms is not permission to capture your screen or microphone and is not permission to send content to an AI provider. Those actions have separate operating-system permission and in-session confirmation steps.

## 2. DeskMate and its open-source license

DeskMate is an open-source hobby project. The DeskMate-authored software is offered under the Apache License, Version 2.0, except for components that carry their own license or notice. The `LICENSE` file controls the software-license grant; these Terms do not replace or narrow rights granted by that license.

The initial core is intended to be free to use. Optional donations are voluntary and do not purchase provider access, API credits, support, or a warranty. If a future release offers paid features or services, their scope, price, and terms must be presented separately before purchase.

## 3. What DeskMate does

DeskMate provides a desktop interface for supported, reviewed AI model providers. It can send user-selected screen content, optional microphone audio, and user prompts to the provider selected by the user. DeskMate is intended to guide and explain; model output can be incorrect, incomplete, outdated, or misleading. You are responsible for checking important information and deciding whether to act on it. Do not rely on DeskMate or a model as the sole source for medical, legal, financial, emergency, or other high-impact decisions.

DeskMate does not control a provider's models, API, availability, safeguards, output, pricing, data processing, or terms. Provider support can change as providers change or withdraw their services.

## 4. Data, privacy, and local storage

The intended MVP is local-first: DeskMate maintainers do not operate a DeskMate account service or receive session content, usage analytics, telemetry, or crash uploads from the app. During setup and API-key validation, DeskMate does not send screen, microphone, or prompt content. Key validation sends only the provider-specific validation request for the entered key, as described before validation. Open-source availability alone is not proof of how a particular binary behaves; use a release you trust.

The desktop app may store preferences, the locally accepted Terms revision and timestamp, and limited session-history metadata on your device. The planned History does not store screen images, audio, prompts, model responses, API keys, or raw provider payloads. API keys are intended to be stored in the operating system's credential store. These are product requirements that must be verified against each released build.

When you start a session with an acknowledged model and grant any required operating-system permission, the provider receives the content identified in DeskMate's provider-specific disclosure. DeskMate remembers the acknowledgement for later sessions with that model until you replace or remove the provider's API key. DeskMate does not decide the provider's data use and does not control its handling. Windows and other operating-system components may also process information needed to provide capture, audio, credential, and notification-area features. DeskMate does not control their handling.

## 5. Third-party providers and model data use

You choose which supported provider and model to use and must review that provider's current terms, privacy notice, data-use rules, account tier, and regional restrictions before sharing content. Some providers or models—particularly some free or trial plans—may use submitted content and model responses to train or improve models or services, retain content, or allow human review. These practices vary by provider, model, endpoint, plan, region, account settings, and time; this is not a claim that every provider uses data in this way.

DeskMate's in-session disclosure is an aid and does not replace the provider's own current terms. Avoid sending sensitive, confidential, regulated, or personal information unless you have confirmed the provider's handling is suitable. You are responsible for having the right and any required consent to capture or share content belonging to you or others.

## 6. API keys, provider charges, and financial risk

You provide and control your own provider account and API key. Key validation and model use may cause provider requests and may incur charges, including charges for tokens, media, or other usage. You pay the provider directly. You are responsible for reviewing its current pricing, quotas, billing settings, and usage controls; protecting your key; and monitoring your provider account. DeskMate does not set provider prices, bill you for provider usage, or guarantee that a request is free or that an estimate is exact.

DeskMate is not financial advice and does not promise savings, income, or a particular financial outcome. To the extent permitted by applicable law, DeskMate's maintainers are not responsible for provider fees, losses resulting from your account or usage choices, or decisions made in reliance on model output. This does not exclude liability or consumer rights that applicable law does not allow the maintainers to exclude or limit.

## 7. Your responsibilities

You agree to:

- use DeskMate lawfully and follow the terms and policies of each provider you choose;
- use capture only for content you are authorized to access and share, and obtain any consent required from other people;
- protect your API keys and provider accounts, and promptly revoke a key if you believe it is exposed;
- review provider disclosures and stop sharing if you do not accept the applicable provider's data practices; and
- not use DeskMate to violate another person's rights, bypass provider restrictions, or send content you are not authorized to share.

## 8. Availability, changes, and support

DeskMate is maintained as a hobby project. It may change, be unavailable, or stop receiving updates. No response time, support service, compatibility with every provider, or continued availability is promised. Updates are user-initiated in the initial version. Changes to these Terms will be identified by a revision and effective date; if a material change requires renewed agreement, DeskMate will request acceptance before the affected use continues.

## 9. Warranty disclaimer

To the maximum extent permitted by applicable law, DeskMate is provided **“as is”** and **“as available,”** without promises that it will be error-free, secure, uninterrupted, compatible with a particular device or provider, or suitable for your purpose. No disclaimer in these Terms removes a warranty or right that applicable law does not allow to be excluded.

## 10. Limitation of liability

To the maximum extent permitted by applicable law, the maintainers and contributors are not liable for indirect, incidental, special, exemplary, punitive, or consequential damages, loss of profits, loss of data, business interruption, provider charges, or financial loss arising from use of or inability to use DeskMate or a third-party provider. This limitation does not apply where applicable law prohibits it, including liability that cannot legally be excluded or limited. Nothing here reduces rights you have under mandatory consumer-protection law.

## 11. Third-party software and services

DeskMate includes or may use third-party software governed by its own license and notices. AI providers and other external services are independent third parties; their terms, privacy practices, availability, and charges apply separately. The DeskMate project does not endorse or control third-party model output. See the repository's `LICENSE` and third-party notices for software licensing.

## 12. Contact and governing law — complete before release

- Maintainer/legal entity: **[owner to provide]**
- Contact address: **[owner to provide]**
- Governing law and venue: **[choose with legal review for intended release regions]**
- Effective date and Terms revision: **[set for the first approved public release]**

Do not publish or present this draft as final until these fields, the privacy wording, provider disclosures, and mandatory consumer terms have been reviewed and approved.
