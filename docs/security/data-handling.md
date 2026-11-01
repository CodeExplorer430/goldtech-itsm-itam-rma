# Client confidentiality and data governance

The uploaded source archives contain historical technical forms, real-looking secrets, personal information, licensing, infrastructure details and unrelated company documents. Authorization to inspect for requirements **does not** authorize publication or model training. Never copy raw archives to source control, CI artifacts, coding agents' prompts, example requests or knowledge stores.

For user/client data in future implementations: identify lawful basis/notice under Philippine privacy requirements; collect the minimum necessary; classify records; role/resource authorization; retention and removal policy; encryption in transit and appropriately protected storage; log sanitization; scoped exports; access logging; human-operated incident response. Confirm policies with client data protection personnel rather than inventing retention periods.

Technical reference handling: sanitize → review with authorized owner → label provenance/date → archive privately → generate synthetic tests → re-review before any AI context is transmitted. Do not republish internal IPs, domain names, network passwords, topology or serials.
