# Pilot acceptance matrix — proposed, not verified

| ID | Scenario | Observable evidence |
|---|---|---|
| AC-01 | Employee submits web ticket; WPF resolves; web displays history | Same ticket ID, valid status transitions and audit actors |
| AC-02 | IT registers asset/service tag; Android QR lookup | Unique identifier; unauthorized tag creation denied |
| AC-03 | Android inspection and WPF component replacement | Correct asset with retained prior/current component history |
| AC-04 | Web RMA intake; WPF assessment; web release | Customer product separate from owned asset, disposition audited |
| AC-05 | Printable service form from authorized records | IDs/fields deterministic, physical signature blank, no forged approvals |
| AC-06 | AI-assisted ticket/worklog/report draft | Source preserved, explicit user acceptance, no invented facts in critical synthetic tests |
| AC-07 | Unauthorized object access and concurrency conflict | 403/404/409 as specified; no inappropriate record leak/overwrite |
| AC-08 | AI unavailable | Core forms/save/report remain functional and AI error is isolated |

Targets (latency, throughput, recovery RPO/RTO, workload and acceptance thresholds) require actual client agreement and measured evidence.
