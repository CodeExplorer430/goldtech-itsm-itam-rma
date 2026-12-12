"""SQL fixtures for isolated local PostgreSQL 18 populated incremental release rehearsals."""

BASELINE_MIGRATIONS = (
    '20261101120408_InitialPilot',
    '20261101204204_VerifiedDiagnosis',
    '20261102125235_ProductService',
    '20261102125255_AssetRegistry',
    '20261103011048_AssetTechnicalHistory',
    '20261103011353_AcceptedDraftOrigins',
)
MISSING_MIGRATION = '20261211003500_PracticalWorkflowAlignment'

POPULATE_SCHEMA_SQL = """
CREATE TABLE public."__EFMigrationsHistory" ("MigrationId" varchar(150) PRIMARY KEY, "ProductVersion" varchar(32) NOT NULL);
CREATE TABLE public."AspNetRoles" ("Id" uuid PRIMARY KEY, "Name" varchar(256));
CREATE TABLE public."AspNetUsers" ("Id" uuid PRIMARY KEY, "UserName" varchar(256) NOT NULL, "Enabled" boolean NOT NULL DEFAULT true);
CREATE TABLE public."AspNetUserRoles" ("UserId" uuid NOT NULL REFERENCES public."AspNetUsers"("Id"), "RoleId" uuid NOT NULL REFERENCES public."AspNetRoles"("Id"), PRIMARY KEY ("UserId", "RoleId"));
CREATE TABLE public."Sessions" ("Id" uuid PRIMARY KEY, "UserId" uuid NOT NULL REFERENCES public."AspNetUsers"("Id"), "TokenHash" text NOT NULL UNIQUE);
CREATE TABLE public."Commands" ("Id" bigint PRIMARY KEY, "ActorId" uuid NOT NULL, "Operation" text NOT NULL, "Key" text NOT NULL);
CREATE TABLE public."Tickets" ("Id" uuid PRIMARY KEY, "RequesterId" uuid NOT NULL REFERENCES public."AspNetUsers"("Id"), "Title" varchar(200) NOT NULL, "Status" text NOT NULL, "Version" bigint NOT NULL DEFAULT 1, "WorkCycle" int NOT NULL DEFAULT 1);
CREATE TABLE public."Diagnoses" ("Id" uuid PRIMARY KEY, "TicketId" uuid NOT NULL REFERENCES public."Tickets"("Id"), "WorkCycle" int NOT NULL, "VerifiedBy" uuid NOT NULL REFERENCES public."AspNetUsers"("Id"), "Text" text NOT NULL, "Evidence" text NOT NULL);
CREATE TABLE public."Events" ("Id" bigint PRIMARY KEY, "TicketId" uuid NOT NULL REFERENCES public."Tickets"("Id"), "ActorId" uuid NOT NULL REFERENCES public."AspNetUsers"("Id"), "Action" text NOT NULL, "Text" text);
CREATE TABLE public."SecurityEvents" ("Id" bigint PRIMARY KEY, "ActorId" uuid NOT NULL, "Action" text NOT NULL);
CREATE TABLE public."DraftOrigins" ("Id" uuid PRIMARY KEY, "TicketId" uuid NOT NULL REFERENCES public."Tickets"("Id"), "ActorId" uuid NOT NULL REFERENCES public."AspNetUsers"("Id"), "Operation" varchar(40) NOT NULL);
CREATE TABLE public."InternalAssets" ("Id" uuid PRIMARY KEY, "ServiceTag" text NOT NULL UNIQUE, "Status" text NOT NULL);
CREATE TABLE public."AssetComponents" ("Id" uuid PRIMARY KEY, "Category" text NOT NULL, "SerialNumber" text NOT NULL);
CREATE TABLE public."ComponentInstallations" ("Id" uuid PRIMARY KEY, "AssetId" uuid NOT NULL REFERENCES public."InternalAssets"("Id"), "ComponentId" uuid NOT NULL REFERENCES public."AssetComponents"("Id"), "Slot" text NOT NULL);
CREATE TABLE public."AssetHistory" ("Id" bigint PRIMARY KEY, "AssetId" uuid NOT NULL REFERENCES public."InternalAssets"("Id"), "Action" text NOT NULL);
CREATE TABLE public."AssetInspections" ("Id" bigint PRIMARY KEY, "AssetId" uuid NOT NULL REFERENCES public."InternalAssets"("Id"), "Summary" text NOT NULL);
CREATE TABLE public."ComponentChanges" ("Id" bigint PRIMARY KEY, "AssetId" uuid NOT NULL REFERENCES public."InternalAssets"("Id"), "Notes" text NOT NULL);
CREATE TABLE public."CustomerProducts" ("Id" uuid PRIMARY KEY, "Model" text NOT NULL, "SerialNumber" text NOT NULL);
CREATE TABLE public."ProductServiceCases" ("Id" uuid PRIMARY KEY, "CustomerProductId" uuid NOT NULL REFERENCES public."CustomerProducts"("Id"), "CaseNumber" text NOT NULL UNIQUE);
CREATE TABLE public."RmaRecords" ("Id" uuid PRIMARY KEY, "CaseId" uuid NOT NULL REFERENCES public."ProductServiceCases"("Id"), "Status" text NOT NULL);
CREATE TABLE public."ProductServiceEvents" ("Id" bigint PRIMARY KEY, "CaseId" uuid NOT NULL REFERENCES public."ProductServiceCases"("Id"), "Action" text NOT NULL);
CREATE SEQUENCE public."AssetServiceTags" START WITH 1 INCREMENT BY 1;
CREATE SEQUENCE public.product_service_number START WITH 1 INCREMENT BY 1;
SELECT setval('public."AssetServiceTags"', 85, true);
SELECT setval('public.product_service_number', 24, true);
CREATE SCHEMA goldtech_operations;
REVOKE ALL ON SCHEMA goldtech_operations FROM PUBLIC;
CREATE TABLE goldtech_operations.seed_target (singleton boolean PRIMARY KEY CHECK (singleton), marker text NOT NULL);
INSERT INTO goldtech_operations.seed_target VALUES (true, 'goldtech-neon-synthetic-v1/rehearsal/br-rehearsal/goldtech_synthetic');
INSERT INTO public."__EFMigrationsHistory" VALUES
  ('20261101120408_InitialPilot', '10.0.0'),
  ('20261101204204_VerifiedDiagnosis', '10.0.0'),
  ('20261102125235_ProductService', '10.0.0'),
  ('20261102125255_AssetRegistry', '10.0.0'),
  ('20261103011048_AssetTechnicalHistory', '10.0.0'),
  ('20261103011353_AcceptedDraftOrigins', '10.0.0');
INSERT INTO public."AspNetRoles" VALUES ('00000000-0000-4000-8000-000000000001', 'Technician'), ('00000000-0000-4000-8000-000000000002', 'Requester');
INSERT INTO public."AspNetUsers" VALUES ('10000000-0000-4000-8000-000000000001', 'tech-01@goldtech.example', true), ('10000000-0000-4000-8000-000000000002', 'sales-01@goldtech.example', true);
INSERT INTO public."AspNetUserRoles" VALUES ('10000000-0000-4000-8000-000000000001', '00000000-0000-4000-8000-000000000001'), ('10000000-0000-4000-8000-000000000002', '00000000-0000-4000-8000-000000000002');
INSERT INTO public."Sessions" VALUES ('20000000-0000-4000-8000-000000000001', '10000000-0000-4000-8000-000000000001', 'hash-tech-01');
INSERT INTO public."Commands" VALUES (1, '10000000-0000-4000-8000-000000000001', 'create_ticket', 'idem-1');
INSERT INTO public."Tickets" VALUES ('11111111-1111-4111-8111-111111111111', '10000000-0000-4000-8000-000000000002', 'Synthetic workstation fan fault', 'InProgress', 2, 1);
INSERT INTO public."Diagnoses" VALUES ('30000000-0000-4000-8000-000000000001', '11111111-1111-4111-8111-111111111111', 1, '10000000-0000-4000-8000-000000000001', 'CPU fan bearing worn', 'Measured 0 RPM under load');
INSERT INTO public."Events" VALUES (1, '11111111-1111-4111-8111-111111111111', '10000000-0000-4000-8000-000000000002', 'Created', 'Initial synthetic intake');
INSERT INTO public."SecurityEvents" VALUES (1, '10000000-0000-4000-8000-000000000001', 'LoginSucceeded');
INSERT INTO public."DraftOrigins" VALUES ('40000000-0000-4000-8000-000000000001', '11111111-1111-4111-8111-111111111111', '10000000-0000-4000-8000-000000000001', 'work_log');
INSERT INTO public."InternalAssets" VALUES ('50000000-0000-4000-8000-000000000001', 'GT-0085', 'Assigned');
INSERT INTO public."AssetComponents" VALUES ('51000000-0000-4000-8000-000000000001', 'SSD', 'SYN-SSD-001');
INSERT INTO public."ComponentInstallations" VALUES ('52000000-0000-4000-8000-000000000001', '50000000-0000-4000-8000-000000000001', '51000000-0000-4000-8000-000000000001', 'M2-1');
INSERT INTO public."AssetHistory" VALUES (1, '50000000-0000-4000-8000-000000000001', 'Registered');
INSERT INTO public."AssetInspections" VALUES (1, '50000000-0000-4000-8000-000000000001', 'Synthetic intake check passed');
INSERT INTO public."ComponentChanges" VALUES (1, '50000000-0000-4000-8000-000000000001', 'Installed initial synthetic SSD');
INSERT INTO public."CustomerProducts" VALUES ('60000000-0000-4000-8000-000000000001', 'SynthBook 14', 'CP-SYN-001');
INSERT INTO public."ProductServiceCases" VALUES ('61000000-0000-4000-8000-000000000001', '60000000-0000-4000-8000-000000000001', 'RMA-0024');
INSERT INTO public."RmaRecords" VALUES ('62000000-0000-4000-8000-000000000001', '61000000-0000-4000-8000-000000000001', 'Assessed');
INSERT INTO public."ProductServiceEvents" VALUES (1, '61000000-0000-4000-8000-000000000001', 'Received');
"""

GRANTS_SQL = """
REVOKE CREATE ON SCHEMA public FROM PUBLIC;
GRANT USAGE ON SCHEMA public TO goldtech_runtime;
GRANT USAGE ON SCHEMA goldtech_operations TO goldtech_runtime;
GRANT SELECT ON goldtech_operations.seed_target TO goldtech_runtime;
ALTER DEFAULT PRIVILEGES IN SCHEMA public REVOKE ALL ON TABLES FROM goldtech_runtime;
ALTER DEFAULT PRIVILEGES IN SCHEMA public REVOKE ALL ON SEQUENCES FROM goldtech_runtime;
REVOKE ALL ON ALL TABLES IN SCHEMA public FROM goldtech_runtime;
REVOKE ALL ON ALL SEQUENCES IN SCHEMA public FROM goldtech_runtime;
GRANT SELECT ON public."__EFMigrationsHistory", public."AspNetRoles", public."AspNetUserRoles" TO goldtech_runtime;
GRANT SELECT, UPDATE ON public."AspNetUsers" TO goldtech_runtime;
GRANT SELECT, INSERT, DELETE ON public."Sessions", public."Commands" TO goldtech_runtime;
GRANT SELECT, INSERT, UPDATE ON public."Tickets", public."InternalAssets", public."ComponentInstallations",
    public."ProductServiceCases", public."RmaRecords" TO goldtech_runtime;
GRANT SELECT, INSERT ON public."Events", public."SecurityEvents", public."Diagnoses", public."DraftOrigins",
    public."AssetHistory", public."AssetInspections", public."ComponentChanges", public."ProductServiceEvents",
    public."AssetComponents", public."CustomerProducts" TO goldtech_runtime;
GRANT USAGE ON SEQUENCE public."AssetServiceTags", public.product_service_number TO goldtech_runtime;
"""

MISSING_MIGRATION_SQL = f"""
BEGIN;
ALTER TABLE public."AspNetUsers" ADD COLUMN "DisplayName" character varying(120);
ALTER TABLE public."Tickets" ADD COLUMN "Department" character varying(120);
ALTER TABLE public."Tickets" ADD COLUMN "EquipmentReference" character varying(120);
ALTER TABLE public."Tickets" ADD COLUMN "Location" character varying(120);
ALTER TABLE public."Tickets" ADD COLUMN "PendingNote" character varying(1000);
ALTER TABLE public."Tickets" ADD COLUMN "PendingReason" character varying(40);
ALTER TABLE public."Diagnoses" ADD COLUMN "CauseStatus" character varying(32) NOT NULL DEFAULT 'ConfirmedCause';
ALTER TABLE public."Diagnoses" ADD COLUMN "OutcomeStatus" character varying(32) NOT NULL DEFAULT 'VerifiedResolved';
INSERT INTO public."__EFMigrationsHistory" ("MigrationId", "ProductVersion")
VALUES ('{MISSING_MIGRATION}', '10.0.0');
COMMIT;
"""
