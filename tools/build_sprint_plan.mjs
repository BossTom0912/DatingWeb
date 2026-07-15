import fs from 'node:fs/promises';
import { SpreadsheetFile, Workbook } from '@oai/artifact-tool';

const outputDir = 'D:/Self_Project/DatingWeb_Project/outputs/sprint-plan-2026-07-13';
const outputFile = `${outputDir}/DatingWeb_MVP_Sprint_Backlog.xlsx`;
const wb = Workbook.create();

const palette = {
  wine: '#7A4E5A',
  rose: '#F7E4E7',
  ivory: '#FFFDF8',
  gold: '#E9D8A6',
  ink: '#3F3436',
  green: '#DDEFE2',
  amber: '#FFF1CC',
  red: '#FCE0E0',
  line: '#DECED1',
  blue: '#E5EFFA',
};

function title(sheet, range, text) {
  sheet.mergeCells(range);
  const cell = sheet.getRange(range);
  cell.values = [[text]];
  cell.format = {
    fill: palette.wine,
    font: { bold: true, color: '#FFFFFF', size: 16 },
    horizontalAlignment: 'left',
    verticalAlignment: 'center',
  };
  cell.format.rowHeight = 28;
}

function header(sheet, range) {
  const cells = sheet.getRange(range);
  cells.format = {
    fill: palette.rose,
    font: { bold: true, color: palette.ink },
    horizontalAlignment: 'center',
    verticalAlignment: 'center',
    wrapText: true,
    borders: { preset: 'bottom', style: 'thin', color: palette.line },
  };
  cells.format.rowHeight = 30;
}

function body(sheet, range) {
  const cells = sheet.getRange(range);
  cells.format = {
    verticalAlignment: 'top',
    wrapText: true,
    borders: { preset: 'bottom', style: 'thin', color: '#EDE3E5' },
  };
}

const assessment = wb.worksheets.add('Assessment');
assessment.showGridLines = false;
title(assessment, 'A1:H1', 'DatingWeb MVP - Requirement Assessment & Delivery Plan');
assessment.getRange('A3:B8').values = [
  ['Assessment date', '2026-07-13'],
  ['Current stage', 'Phase 1 closeout / integration'],
  ['Release state', 'Not MVP-ready'],
  ['Jira result', 'Connected to SCRUM project, but current connector cannot create or assign Jira Sprints.'],
  ['Primary evidence', 'MVP scope, API contract, acceptance criteria, controllers/services, current FE implementation.'],
  ['Recommended next action', 'Execute Sprint 1 before starting any Phase 2 feature API.'],
];
assessment.getRange('A3:A8').format = { fill: palette.rose, font: { bold: true, color: palette.ink } };
assessment.getRange('A3:B8').format.wrapText = true;
assessment.getRange('A3:B8').format.borders = { preset: 'all', style: 'thin', color: palette.line };
assessment.getRange('A10:H10').values = [[
  'MVP area', 'Requirement status', 'Evidence in repository', 'Critical gap before MVP', 'Priority', 'Suggested sprint', 'Delivery confidence', 'Assessment',
]];
header(assessment, 'A10:H10');
const areas = [
  ['Foundation & schema', 'Implemented', 'MVP/contract/rule docs, SQL schema, EF persistence and response/error baseline exist.', 'Apply and verify PendingRegistrations migration in every target DB.', 'P0', 'Sprint 1', 'High', 'Good foundation; keep schema drift under control.'],
  ['Auth, profile & Aura ID', 'Partial', 'Register/verify/login/refresh/logout endpoints; profile and Aura ID APIs; FE OTP/session screen.', 'SMTP delivery is not working; FE lacks refresh/logout API integration and automated auth tests.', 'P0', 'Sprint 1', 'Medium', 'Core exists but cannot be declared production-ready.'],
  ['Couple invitation & active couple', 'Partial', 'Send/list/accept/reject/cancel invitations and GET current couple exist; FE pairing flow works against these APIs.', 'Disconnect and couple history API are missing; no end-to-end concurrency/security test evidence.', 'P0', 'Sprint 1', 'Medium', 'Current feature activates product but lifecycle is incomplete.'],
  ['Dashboard', 'Not started', 'Dashboard visual screen uses DEFAULT/localStorage data only.', 'GET /api/dashboard and live FE integration are absent.', 'P0', 'Sprint 1', 'Low', 'Do not treat the current visual dashboard as delivered.'],
  ['Memory Map', 'Not started', 'Schema/domain configuration and a mock FE screen exist.', 'No controller/service/API/file abstraction; no member-scoped CRUD.', 'P1', 'Sprint 2', 'Low', 'Build API before replacing mock state.'],
  ['Food Roulette', 'Not started', 'Schema/domain entities and mock FE exist.', 'No CRUD, spin transaction/history API, or FE integration.', 'P1', 'Sprint 3', 'Low', 'Feature is currently presentation only.'],
  ['Date Planner', 'Not started', 'Schema/domain entities and mock FE exist.', 'No date-plan/activity/checklist/diary API or coupled authorization.', 'P1', 'Sprint 3', 'Low', 'Requires service and contract design first.'],
  ['Piggy Bank', 'Not started', 'Schema/domain entities and mock FE exist.', 'No goal/ledger API or atomic balance update implementation.', 'P1', 'Sprint 4', 'Low', 'Financial ledger rules require transaction tests.'],
  ['Notifications', 'Not started', 'Schema exists; invitation UI currently polls directly.', 'No database notification create/list/read API or settings integration.', 'P2', 'Sprint 4', 'Low', 'Keep delivery database-only in MVP.'],
  ['Role/policy & operations baseline', 'Partial', 'Roles, policies, settings, audit schema and authorization helpers exist.', 'No verification suite proving all access boundaries; operational UI is out of MVP.', 'P1', 'Sprint 5', 'Medium', 'Hardening work, not user-facing scope.'],
];
assessment.getRange(`A11:H${10 + areas.length}`).values = areas;
body(assessment, `A11:H${10 + areas.length}`);
assessment.getRange(`B11:B${10 + areas.length}`).conditionalFormats.add('containsText', { text: 'Implemented', format: { fill: palette.green, font: { bold: true, color: '#24623A' } } });
assessment.getRange(`B11:B${10 + areas.length}`).conditionalFormats.add('containsText', { text: 'Partial', format: { fill: palette.amber, font: { bold: true, color: '#8A5A00' } } });
assessment.getRange(`B11:B${10 + areas.length}`).conditionalFormats.add('containsText', { text: 'Not started', format: { fill: palette.red, font: { bold: true, color: '#8A2D2D' } } });
assessment.getRange('A23:D23').values = [['Coverage summary', 'Count', 'Formula source', 'Interpretation']];
header(assessment, 'A23:D23');
assessment.getRange('A24:D26').values = [
  ['Implemented areas', null, 'Status column', 'Foundation only is fully implemented.'],
  ['Partial areas', null, 'Status column', 'Needs closure before feature expansion.'],
  ['Not started areas', null, 'Status column', 'API + integration work remains.'],
];
assessment.getRange('B24:B26').formulas = [["=COUNTIF($B$11:$B$20,\"Implemented\")"], ["=COUNTIF($B$11:$B$20,\"Partial\")"], ["=COUNTIF($B$11:$B$20,\"Not started\")"]];
body(assessment, 'A24:D26');

const sprints = wb.worksheets.add('Sprints');
sprints.showGridLines = false;
title(sprints, 'A1:J1', 'Delivery Sprints - 2 Weeks Each');
sprints.getRange('A3:J3').values = [[
  'Sprint', 'Phase', 'Goal', 'Scope / deliverables', 'Dependencies', 'Exit criteria', 'Priority', 'Estimated points', 'Status', 'Jira recommendation',
]];
header(sprints, 'A3:J3');
const sprintRows = [
  ['Sprint 1', 'Close Phase 1', 'Make authentication, couple lifecycle and dashboard real end-to-end.', 'SMTP/app password configuration; auth refresh/logout client flow; DB migration verification; disconnect/history; dashboard API; remove dashboard local mocks; integration/security tests.', 'Working SQL Server and SMTP; existing Auth/Couple APIs.', 'Two accounts can register/verify/login/connect/disconnect; dashboard comes from API; key acceptance criteria pass.', 'P0', 34, 'Ready', 'Create an Epic: Phase 1 Stabilization, then create the linked stories below.'],
  ['Sprint 2', 'Phase 2A', 'Deliver private Memory Map with safe image metadata.', 'Memory CRUD/list/filter/favorite; couple member authorization; file abstraction and validation; FE Memory Map wired to API; pagination tests.', 'Sprint 1 active-couple/read-only rules.', 'A connected couple can create/list/edit/delete/favorite a memory; other couples cannot access it.', 'P1', 30, 'Planned', 'Epic: Memory Map.'],
  ['Sprint 3', 'Phase 2B', 'Deliver day-to-day couple planning features.', 'Food item CRUD + spin/history; date plan CRUD/status; activities/checklist/diary; FE integrations; authorization/list tests.', 'Sprint 1 authorization; active couple context.', 'Food roulette persists result; date plan and checklist lifecycle work for both partners.', 'P1', 38, 'Planned', 'Epics: Food Roulette and Date Planner.'],
  ['Sprint 4', 'Phase 2C', 'Deliver shared saving ledger and in-app notifications.', 'Piggy goal lifecycle; atomic contribution/withdrawal/adjustment ledger; notification list/read/settings; FE integrations; transaction tests.', 'Sprint 1 active couple; audit/error conventions.', 'Balances reconcile with ledger; notification records are private and can be marked read.', 'P1/P2', 32, 'Planned', 'Epics: Piggy Bank and Notifications.'],
  ['Sprint 5', 'MVP hardening', 'Prove MVP readiness and close non-functional gaps.', 'Acceptance automation; authorization/cross-couple tests; rate limiting; logging/audit checks; accessibility/mobile pass; CI; deployment/runbook; final smoke test.', 'All feature APIs from Sprints 1-4.', 'MVP acceptance checklist is verified; build/test/deployment are repeatable.', 'P0', 28, 'Planned', 'Epic: MVP Release Readiness.'],
];
sprints.getRange(`A4:J${3 + sprintRows.length}`).values = sprintRows;
body(sprints, `A4:J${3 + sprintRows.length}`);
sprints.getRange('I4:I8').dataValidation = { rule: { type: 'list', values: ['Ready', 'Planned', 'In Progress', 'Done', 'Blocked'] } };

const backlog = wb.worksheets.add('Detailed Backlog');
backlog.showGridLines = false;
title(backlog, 'A1:L1', 'Detailed Sprint Backlog - Ready for Jira Work Items');
backlog.getRange('A3:L3').values = [[
  'Sprint', 'Backlog ID', 'Issue type', 'Epic', 'Summary', 'Implementation detail', 'Acceptance / test evidence', 'Owner', 'Priority', 'Estimate', 'Dependency', 'Initial status',
]];
header(backlog, 'A3:L3');
const backlogRows = [
  ['Sprint 1', 'DW-101', 'Task', 'Phase 1 Stabilization', 'Apply pending-registration DB migration in every environment', 'Run 2026-07-13-add-pending-registrations.sql, confirm no unverified user is persisted and expiry cleanup works.', 'Register without OTP leaves no Users/UserProfiles row; expiry is 10 minutes.', 'BE', 'P0', 3, 'SQL access', 'Ready'],
  ['Sprint 1', 'DW-102', 'Bug', 'Phase 1 Stabilization', 'Fix SMTP verification email delivery', 'Configure Gmail app password through local secrets/environment; validate TLS, sender and recipient; do not commit secret.', 'A real recipient receives OTP; failed delivery deletes pending registration and returns stable error.', 'BE', 'P0', 5, 'DW-101', 'Blocked'],
  ['Sprint 1', 'DW-103', 'Story', 'Phase 1 Stabilization', 'Complete FE token refresh and API logout', 'Add central API client/interceptor, refresh on expired access token, call logout endpoint before clearing local session.', 'Expired token refreshes once; logout revokes session; invalid refresh returns controlled sign-out.', 'FE+BE', 'P0', 5, 'Auth APIs', 'Ready'],
  ['Sprint 1', 'DW-104', 'Story', 'Phase 1 Stabilization', 'Implement disconnect and couple history APIs', 'Add POST /api/couples/current/disconnect and GET /api/couples/history with ownership and read-only lifecycle rules.', 'AC-COUPLE-01 to AC-COUPLE-04 pass.', 'BE', 'P0', 8, 'Couple service', 'Ready'],
  ['Sprint 1', 'DW-105', 'Story', 'Phase 1 Stabilization', 'Wire disconnect/history experience in FE', 'Replace local isConnected toggle with API calls and show correct pairing state/history result.', 'Refreshing after disconnect keeps user unpaired; old couple cannot be edited.', 'FE', 'P0', 5, 'DW-104', 'Planned'],
  ['Sprint 1', 'DW-106', 'Story', 'Phase 1 Stabilization', 'Build API-backed couple dashboard', 'Create GET /api/dashboard with couple/partner/day count and summary counts; remove DEFAULT dashboard source for authenticated flow.', 'AC-DASH-01 and AC-DASH-02 pass; no active couple returns explicit state.', 'BE+FE', 'P0', 8, 'DW-104', 'Planned'],
  ['Sprint 1', 'DW-107', 'Task', 'Phase 1 Stabilization', 'Add auth and invitation integration tests', 'Cover register/verify/login/refresh/logout, invite self/duplicate/reverse, accept race, reject/cancel, member scoping.', 'Key AC-AUTH and AC-INV cases run in CI or documented repeatable test suite.', 'BE', 'P0', 8, 'DW-101,DW-102', 'Planned'],
  ['Sprint 1', 'DW-108', 'Task', 'Phase 1 Stabilization', 'Phase 1 end-to-end smoke test', 'Run two-account UI flow against SQL Server and SMTP; capture known setup instructions and test data cleanup.', 'A fresh environment can complete the activation journey without manual DB repair.', 'QA', 'P0', 3, 'DW-102,DW-106,DW-107', 'Planned'],
  ['Sprint 2', 'DW-201', 'Story', 'Memory Map', 'Implement memory CRUD and paged list API', 'Create contracts/service/controller for couple-scoped create, update, soft delete, list/filter/sort and favorite.', 'AC-MEM-01, AC-MEM-02, AC-MEM-03, AC-MEM-05 pass.', 'BE', 'P1', 10, 'Sprint 1', 'Planned'],
  ['Sprint 2', 'DW-202', 'Story', 'Memory Map', 'Implement file abstraction and memory image validation', 'Add file metadata service, extension/MIME/size checks, max image count and secure authorization.', 'AC-MEM-04 and file validation criteria pass.', 'BE', 'P1', 8, 'DW-201', 'Planned'],
  ['Sprint 2', 'DW-203', 'Story', 'Memory Map', 'Connect Memory Map FE to real API', 'Replace localStorage/default memories with loading, empty, CRUD and image states.', 'A couple sees only its own persisted memories after reload.', 'FE', 'P1', 8, 'DW-201,DW-202', 'Planned'],
  ['Sprint 2', 'DW-204', 'Task', 'Memory Map', 'Memory authorization and pagination test suite', 'Test cross-couple access, deleted records, list sort/filter and limits.', 'No foreign-couple data is exposed.', 'BE+QA', 'P1', 4, 'DW-201,DW-202', 'Planned'],
  ['Sprint 3', 'DW-301', 'Story', 'Food Roulette', 'Implement food item CRUD and roulette spin history', 'Couple-scoped CRUD, active-item validation, random spin and persisted result.', 'AC-FOOD-01 to AC-FOOD-04 pass.', 'BE', 'P1', 10, 'Sprint 1', 'Planned'],
  ['Sprint 3', 'DW-302', 'Story', 'Food Roulette', 'Connect Food Roulette FE to API', 'Load/manage food items and show persisted spin result/history.', 'Data survives refresh and is scoped to active couple.', 'FE', 'P1', 5, 'DW-301', 'Planned'],
  ['Sprint 3', 'DW-303', 'Story', 'Date Planner', 'Implement date plan lifecycle API', 'Create/update/list/status change; pagination/filter/sort; active-couple authorization.', 'AC-DATE-01 and AC-DATE-04 pass.', 'BE', 'P1', 9, 'Sprint 1', 'Planned'],
  ['Sprint 3', 'DW-304', 'Story', 'Date Planner', 'Implement activities, checklist and diary APIs', 'CRUD activities/checklist, completion state, private/couple diary notes.', 'AC-DATE-02, AC-DATE-03 and AC-DATE-05 pass.', 'BE', 'P1', 9, 'DW-303', 'Planned'],
  ['Sprint 3', 'DW-305', 'Story', 'Date Planner', 'Connect Date Planner FE to API', 'Replace mock planner state with API-backed plan/detail editor and error states.', 'Both partners see consistent plan state after reload.', 'FE', 'P1', 5, 'DW-303,DW-304', 'Planned'],
  ['Sprint 4', 'DW-401', 'Story', 'Piggy Bank', 'Implement saving goal lifecycle API', 'Create/update/archive/list goals scoped to active couple.', 'AC-PIGGY-01 and AC-PIGGY-06 pass.', 'BE', 'P1', 7, 'Sprint 1', 'Planned'],
  ['Sprint 4', 'DW-402', 'Story', 'Piggy Bank', 'Implement atomic piggy-bank ledger', 'Contribution, withdrawal and adjustment create transaction and update current amount in one DB transaction.', 'AC-PIGGY-02 through AC-PIGGY-05 pass; balance reconciles.', 'BE', 'P1', 10, 'DW-401', 'Planned'],
  ['Sprint 4', 'DW-403', 'Story', 'Piggy Bank', 'Connect savings FE to goal and ledger APIs', 'Replace localStorage financial data with API-backed goal/transactions and validation.', 'Couple sees same ledger after login on another device.', 'FE', 'P1', 6, 'DW-401,DW-402', 'Planned'],
  ['Sprint 4', 'DW-404', 'Story', 'Notifications', 'Implement database notification APIs and settings', 'Create/list/mark read/mark all read plus user notification preferences; no push/email delivery.', 'AC-NOTI-01 to AC-NOTI-03 pass.', 'BE', 'P2', 6, 'Sprint 1', 'Planned'],
  ['Sprint 4', 'DW-405', 'Story', 'Notifications', 'Add notification center FE', 'Show unread state, mark read, and empty/error/loading states.', 'Notifications remain private to the signed-in user.', 'FE', 'P2', 3, 'DW-404', 'Planned'],
  ['Sprint 5', 'DW-501', 'Task', 'MVP Release Readiness', 'Automate acceptance and authorization regression suite', 'Cover all P0/P1 acceptance criteria, cross-user/couple security and token reuse rules.', 'Repeatable green test report in CI.', 'BE+QA', 'P0', 10, 'Sprints 1-4', 'Planned'],
  ['Sprint 5', 'DW-502', 'Task', 'MVP Release Readiness', 'Apply security, privacy and rate-limit requirements', 'Rate limits for register/login/invites, secure headers/log redaction, audit checks and config validation.', 'NFR security/privacy criteria verified.', 'BE', 'P0', 6, 'DW-501', 'Planned'],
  ['Sprint 5', 'DW-503', 'Task', 'MVP Release Readiness', 'Perform responsive and accessibility QA', 'Keyboard flows, OTP usability, contrast, validation announcements, mobile layout and error UX.', 'Critical web flows pass manual QA on desktop/mobile.', 'FE+QA', 'P1', 5, 'Sprints 1-4', 'Planned'],
  ['Sprint 5', 'DW-504', 'Task', 'MVP Release Readiness', 'Build CI/deployment runbook and release checklist', 'Document environment variables, migration path, health check, rollback and smoke test.', 'A new environment can deploy without hidden local setup.', 'DevOps+BE', 'P0', 4, 'DW-501,DW-502', 'Planned'],
];
backlog.getRange(`A4:L${3 + backlogRows.length}`).values = backlogRows;
body(backlog, `A4:L${3 + backlogRows.length}`);
backlog.getRange(`A4:A${3 + backlogRows.length}`).dataValidation = { rule: { type: 'list', values: ['Sprint 1', 'Sprint 2', 'Sprint 3', 'Sprint 4', 'Sprint 5'] } };
backlog.getRange(`C4:C${3 + backlogRows.length}`).dataValidation = { rule: { type: 'list', values: ['Epic', 'Story', 'Task', 'Bug'] } };
backlog.getRange(`I4:I${3 + backlogRows.length}`).dataValidation = { rule: { type: 'list', values: ['P0', 'P1', 'P2', 'P3'] } };
backlog.getRange(`L4:L${3 + backlogRows.length}`).dataValidation = { rule: { type: 'list', values: ['Ready', 'Planned', 'In Progress', 'Done', 'Blocked'] } };
backlog.getRange(`I4:I${3 + backlogRows.length}`).conditionalFormats.add('containsText', { text: 'P0', format: { fill: palette.red, font: { bold: true, color: '#8A2D2D' } } });
backlog.getRange(`I4:I${3 + backlogRows.length}`).conditionalFormats.add('containsText', { text: 'P1', format: { fill: palette.amber, font: { bold: true, color: '#8A5A00' } } });

const risks = wb.worksheets.add('Risks & Decisions');
risks.showGridLines = false;
title(risks, 'A1:F1', 'Risks, Decisions and Required Inputs');
risks.getRange('A3:F3').values = [['ID', 'Risk / decision', 'Impact', 'Action', 'Owner', 'Target sprint']];
header(risks, 'A3:F3');
const riskRows = [
  ['R-01', 'SMTP authentication currently fails.', 'Blocks real account activation and full OTP QA.', 'Create/revoke Google app password, set local secret only, restart API, run two-account smoke test.', 'Tom + BE', 'Sprint 1'],
  ['R-02', 'Current dashboard feature data is mock/localStorage.', 'Users may assume persistence that does not exist in SQL Server.', 'Ship GET /api/dashboard and replace authenticated mock data before feature demos.', 'FE + BE', 'Sprint 1'],
  ['R-03', 'Couple disconnect/history are in the contract but missing from controllers.', 'Lifecycle/read-only rule cannot be verified.', 'Implement APIs and front-end confirmation/history flow.', 'BE + FE', 'Sprint 1'],
  ['R-04', 'Phase 2 UI exists before services/APIs.', 'Feature scope can drift from contracts and security rules.', 'Create API/acceptance tests before wiring each mock screen.', 'Tech lead', 'Sprints 2-4'],
  ['R-05', 'MVP scope document conflicts with current email-OTP decision.', 'Scope traceability becomes ambiguous.', 'Approve OTP as an intentional MVP amendment and update scope/traceability/AC documents.', 'Tom', 'Sprint 1'],
  ['R-06', 'Jira connector has work-item scope but no Sprint/Board API.', 'Cannot create/assign a true Jira Sprint programmatically.', 'Create Sprints manually in SCRUM and import/work through the Detailed Backlog sheet.', 'Tom', 'Before Sprint 1'],
];
risks.getRange(`A4:F${3 + riskRows.length}`).values = riskRows;
body(risks, `A4:F${3 + riskRows.length}`);

for (const sheet of [assessment, sprints, backlog, risks]) {
  sheet.freezePanes.freezeRows(sheet === assessment ? 10 : 3);
}

assessment.getRange('A:A').format.columnWidth = 24;
assessment.getRange('B:B').format.columnWidth = 18;
assessment.getRange('C:C').format.columnWidth = 34;
assessment.getRange('D:D').format.columnWidth = 42;
assessment.getRange('E:E').format.columnWidth = 12;
assessment.getRange('F:F').format.columnWidth = 16;
assessment.getRange('G:G').format.columnWidth = 18;
assessment.getRange('H:H').format.columnWidth = 40;
sprints.getRange('A:A').format.columnWidth = 13;
sprints.getRange('B:B').format.columnWidth = 18;
sprints.getRange('C:C').format.columnWidth = 32;
sprints.getRange('D:D').format.columnWidth = 58;
sprints.getRange('E:E').format.columnWidth = 32;
sprints.getRange('F:F').format.columnWidth = 48;
sprints.getRange('G:G').format.columnWidth = 12;
sprints.getRange('H:H').format.columnWidth = 15;
sprints.getRange('I:I').format.columnWidth = 14;
sprints.getRange('J:J').format.columnWidth = 48;
for (const col of ['A', 'B', 'C', 'D', 'E', 'F', 'G', 'H', 'I', 'J', 'K', 'L']) backlog.getRange(`${col}:${col}`).format.columnWidth = 18;
backlog.getRange('E:E').format.columnWidth = 42;
backlog.getRange('F:F').format.columnWidth = 58;
backlog.getRange('G:G').format.columnWidth = 46;
backlog.getRange('J:J').format.columnWidth = 12;
backlog.getRange('K:K').format.columnWidth = 20;
risks.getRange('A:A').format.columnWidth = 12;
risks.getRange('B:B').format.columnWidth = 38;
risks.getRange('C:C').format.columnWidth = 42;
risks.getRange('D:D').format.columnWidth = 60;
risks.getRange('E:E').format.columnWidth = 20;
risks.getRange('F:F').format.columnWidth = 18;

await fs.mkdir(outputDir, { recursive: true });
const assessmentCheck = await wb.inspect({
  kind: 'table',
  range: 'Assessment!A1:H26',
  include: 'values,formulas',
  tableMaxRows: 26,
  tableMaxCols: 8,
});
const formulaErrors = await wb.inspect({
  kind: 'match',
  searchTerm: '#REF!|#DIV/0!|#VALUE!|#NAME\\?|#N/A',
  options: { useRegex: true, maxResults: 100 },
  summary: 'formula error scan',
});
await fs.writeFile(`${outputDir}/verification.txt`, `${assessmentCheck.ndjson}\n${formulaErrors.ndjson}`, 'utf8');
for (const sheetName of ['Assessment', 'Sprints', 'Detailed Backlog', 'Risks & Decisions']) {
  const preview = await wb.render({ sheetName, autoCrop: 'all', scale: 1, format: 'png' });
  await fs.writeFile(`${outputDir}/${sheetName.replaceAll(' ', '_').replaceAll('&', 'and')}.png`, new Uint8Array(await preview.arrayBuffer()));
}
const exported = await SpreadsheetFile.exportXlsx(wb);
await exported.save(outputFile);
console.log(outputFile);
