# Security

Report suspected vulnerabilities privately to [Marsel Otska](mailto:marselotska@gmail.com) or use GitHub's private vulnerability reporting feature when available. Include the affected version, impact and a minimal reproduction with synthetic files. Never post credentials or real documents in an issue.

## Deployment boundary

Folioform is a local portfolio demonstration. The sample stack has no user authentication or account-level file authorization. A session identifier is not proof of identity. Keep all ports on loopback. Before hosting, add authentication, per-user access checks, TLS, upload scanning, request and spending limits, and network isolation for internal services.

Use the latest revision. Versions through v0.2.0 published container ports on all interfaces and included outdated development dependencies. Keep the Vite development server local.

## Data handling

- Use synthetic, non-confidential material. Files are stored in S3. Extracted text, questions and history can reach embedding, reranking and language model services. Review provider retention and billing terms before use.
- Starting over changes the session. It does not erase stored objects. Use a private S3 bucket with public access blocked, encryption, a lifecycle expiration policy and narrowly scoped credentials. Review Redis, Qdrant and backup retention separately.
- Keep secrets out of Git, logs, screenshots and frontend configuration. Anything in a Vite client bundle can be read by visitors. Use temporary AWS credentials where possible and rotate exposed keys immediately.
- Run dependency audits and a history secret scan before releases. A clean scan does not guarantee security.
