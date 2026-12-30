import { useEffect, useState } from 'react';
import { Link, Route, Routes, useLocation, useNavigationType } from 'react-router-dom';
import { asIn, isHrIn, isPartHrIn, rolesIn, session, useApi, type AreaKey, type Me, type Role } from './api';
import { languageNames, useI18n, type Language } from './i18n';
import type { Messages } from './locales/en';
import { Assistant } from './Assistant';
import { Bar, Menu, useKept } from './Shell';
import { AttendancePage } from './pages/Attendance';
import { Leave } from './pages/Leave';
import { TimeSetupPage } from './pages/TimeSetup';
import { Accounts } from './pages/Accounts';
import { AuditPage } from './pages/Audit';
import { CompanyPage } from './pages/Company';
import { CustomFields } from './pages/CustomFields';
import { NewEmployee } from './pages/NewEmployee';
import { PersonFormSetup } from './pages/PersonFormSetup';
import { Integration } from './pages/Integration';
import { MySecurityPage } from './pages/MySecurity';
import { SystemPage } from './pages/System';
import { ApprovalPage, Approvals } from './pages/Approvals';
import { ChangeRequest } from './pages/ChangeRequest';
import { EmployeePage } from './pages/EmployeePage';
import { Employees } from './pages/Employees';
import { Matters } from './pages/Matters';
import { Home } from './pages/Home';
import { Organisation } from './pages/Organisation';
import { AiControl } from './pages/AiControl';
import { Expenses } from './pages/Expenses';
import { Loans } from './pages/Loans';
import { Benefits } from './pages/Benefits';
import { Raises } from './pages/Raises';
import { Pay, PayslipPage } from './pages/Pay';
import { Payroll, RunPage } from './pages/Payroll';
import { PaySetupPage } from './pages/PaySetup';
import { ExitsPage } from './pages/Exits';
import { ExtraPage } from './pages/Extras';
import { FundPage } from './pages/Fund';
import { SettlementPage } from './pages/Settlements';
import { GoalsPage } from './pages/Goals';
import { Performance } from './pages/Performance';
import { PerformanceSetupPage } from './pages/PerformanceSetup';
import { ReviewPage } from './pages/Review';
import { Skills } from './pages/Skills';
import { Policies, PolicyEditPage, PolicyPage } from './pages/Policies';
import { ApplicationPage } from './pages/Application';
import { Interviews } from './pages/Interviews';
import { Jobs } from './pages/Jobs';
import { LetterPage } from './pages/Letter';
import { DataCheckPage, SetupPage } from './pages/Checks';
import { CertificatePage } from './pages/Certificate';
import { AssetPage, Assets, AssetsAdmin } from './pages/Assets';
import { ContractorPage } from './pages/Contractors';
import { AssetCount, AssetLabels } from './pages/AssetCount';
import { Compliance, DisciplinePage, DutyTaskPage, IncidentPage } from './pages/Compliance';
import { Documents, DocumentsAdmin } from './pages/Documents';
import { ArticlePage, Helpdesk, TicketPage } from './pages/Helpdesk';
import { LetterPage as IssuedLetterPage, LettersPrintPage } from './pages/Letters';
import { Analytics } from './pages/Analytics';
import { CasePage } from './pages/Cases';
import { Engagement } from './pages/Engagement';
import { EngagementAdmin } from './pages/EngagementAdmin';
import { EventPage } from './pages/Events';
import { SurveyEditPage, SurveyPage, SurveyResultsPage } from './pages/Surveys';
import { ExamPage, ResultPage } from './pages/Exam';
import { ExamAdminPage, Exams, ExamVersionPage } from './pages/Exams';
import { LearnPage } from './pages/Learn';
import { Training } from './pages/Training';
import { CoursePage, TrainingAdmin, VersionPage } from './pages/TrainingAdmin';
import { Tasks } from './pages/Tasks';
import { Recruitment, RequisitionPage } from './pages/Recruitment';
import { SignIn } from './pages/SignIn';
import { Workflow } from './pages/Workflow';
import { Loaded, Page, useFreshNames } from './ui';

export const groups = ['myWork', 'peopleOrg', 'money', 'masterData', 'system'] as const;
export type Section = { path: string; area?: AreaKey; text: keyof Messages; note: keyof Messages; group: (typeof groups)[number] };

/** What this person can open. The server checks every request again; this only keeps dead ends off the screen. */
export function sectionsFor(me: Me): Section[] {
  const has = (area: AreaKey, ...roles: Role[]) => rolesIn(me, area).some((r) => roles.includes(r));
  const hr = (area: AreaKey) => isHrIn(me, area);
  const part = (area: AreaKey) => isPartHrIn(me, area);
  const own = !!me.employmentId;
  const pays = (area: AreaKey) => has(area, 'Payroll', 'HrHead');
  const keeps = me.roles.includes('Administrator');
  const all: [boolean, Section][] = [
    [true, { path: '/approvals', text: 'approvals', note: 'needsDecision', group: 'myWork' }],
    [true, { path: '/matters', text: 'matters', note: 'mattersTile', group: 'myWork' }],
    [hr('leave') || part('leave') || own, { path: '/leave', area: 'leave', text: 'leave', note: 'leaveTile', group: 'myWork' }],
    [hr('attendance') || part('attendance') || own, { path: '/attendance', area: 'attendance', text: 'attendance', note: 'attendanceNote', group: 'myWork' }],
    [hr('employees') || part('employees') || me.isManager, { path: '/change', area: 'employees', text: 'change', note: 'transferOrPromotion', group: 'myWork' }],
    [hr('employees') || part('employees') || own, { path: '/tasks', area: 'employees', text: 'tasks', note: 'tasksNote', group: 'myWork' }],
    [hr('performance') || own, { path: '/performance', area: 'performance', text: 'performance', note: 'performanceNote', group: 'myWork' }],
    [own, { path: '/training', area: 'training', text: 'training', note: 'trainingNote', group: 'myWork' }],
    [hr('engagement') || own || has('engagement', 'CaseHandler', 'Management'), { path: '/engagement', area: 'engagement', text: 'engagement', note: 'engagementNote', group: 'myWork' }],
    [true, { path: '/helpdesk', area: 'helpdesk', text: 'help', note: 'helpNote', group: 'myWork' }],
    [true, { path: '/documents', area: 'documents', text: 'doc.title', note: 'doc.note', group: 'myWork' }],
    [own, { path: '/assets', area: 'assets', text: 'assets', note: 'assetsNote', group: 'myWork' }],
    [hr('compliance') || own || has('compliance', 'ComplianceOfficer', 'CaseHandler', 'Management'), { path: '/compliance', area: 'compliance', text: 'comp.title', note: 'comp.note', group: 'myWork' }],
    [pays('analytics') || hr('analytics') || me.isManager || has('analytics', 'Management'), { path: '/analytics', area: 'analytics', text: 'ana.title', note: 'ana.note', group: 'peopleOrg' }],
    [hr('engagement') || has('engagement', 'Management'), { path: '/engagement-admin', area: 'engagement', text: 'engagementAdmin', note: 'engagementAdminNote', group: 'peopleOrg' }],
    [hr('documents'), { path: '/documents-admin', area: 'documents', text: 'doc.admin', note: 'doc.adminNote', group: 'peopleOrg' }],
    [hr('assets') || has('assets', 'AssetManager', 'Management'), { path: '/assets-admin', area: 'assets', text: 'assetsAdmin', note: 'assetsAdminNote', group: 'peopleOrg' }],
    [hr('training') || has('training', 'TrainingManager'), { path: '/training-admin', area: 'training', text: 'trainingAdmin', note: 'trainingAdminNote', group: 'peopleOrg' }],
    [hr('training') || has('training', 'TrainingManager'), { path: '/exams', area: 'training', text: 'exams', note: 'examsNote', group: 'peopleOrg' }],
    [hr('performance') || own, { path: '/skills', area: 'performance', text: 'skills', note: 'skillsNote', group: 'peopleOrg' }],
    [own, { path: '/interviews', area: 'recruitment', text: 'interviews', note: 'interviewsNote', group: 'myWork' }],
    [hr('employees') || part('employees') || pays('payroll') || own, { path: '/employees', area: 'employees', text: 'employees', note: 'jobInfo', group: 'peopleOrg' }],
    [hr('recruitment') || me.isManager, { path: '/recruitment', area: 'recruitment', text: 'recruitment', note: 'openPositions', group: 'peopleOrg' }],
    [own, { path: '/jobs', area: 'recruitment', text: 'jobs', note: 'jobsNote', group: 'peopleOrg' }],
    [hr('organization') || has('organization', 'Management'), { path: '/organisation', area: 'organization', text: 'organisation', note: 'vacancies', group: 'peopleOrg' }],
    [true, { path: '/policies', area: 'policies', text: 'policies', note: 'policiesNote', group: 'myWork' }],
    [own, { path: '/pay', area: 'payroll', text: 'myPay', note: 'myPayNote', group: 'money' }],
    [pays('loans') || own, { path: '/loans', area: 'loans', text: 'loans', note: 'loansNote', group: 'money' }],
    [pays('benefits') || own, { path: '/benefits', area: 'benefits', text: 'ben.title', note: 'ben.note', group: 'money' }],
    [pays('payroll') || me.isManager, { path: '/raises', area: 'payroll', text: 'raise.title', note: 'raise.tile', group: 'money' }],
    [pays('expenses') || own, { path: '/expenses', area: 'expenses', text: 'expenses', note: 'expensesNote', group: 'money' }],
    [pays('payroll'), { path: '/payroll', area: 'payroll', text: 'payroll', note: 'payrollNote', group: 'money' }],
    [hr('workflow'), { path: '/workflow', area: 'workflow', text: 'workflow', note: 'stepsAndApprovers', group: 'masterData' }],
    [hr('attendance') || hr('leave'), { path: '/time-setup', area: 'attendance', text: 'timeSetup', note: 'timeSetupNote', group: 'masterData' }],
    [hr('performance'), { path: '/performance-setup', area: 'performance', text: 'performanceSetup', note: 'performanceSetupNote', group: 'masterData' }],
    [pays('payroll'), { path: '/pay-setup', area: 'payroll', text: 'paySetup', note: 'paySetupNote', group: 'masterData' }],
    [hr('assistant'), { path: '/ai', area: 'assistant', text: 'aiControl', note: 'aiControlNote', group: 'masterData' }],
    [has('employees', 'HrAdmin'), { path: '/person-form', text: 'pf.setup', note: 'pf.setupNote', group: 'masterData' }],
    [keeps || has('employees', 'HrAdmin'), { path: '/custom-fields', text: 'cf.title', note: 'cf.note', group: 'masterData' }],
    [keeps || me.roles.some((r) => r === 'HrAdmin' || r === 'HrHead' || r === 'Payroll'), { path: '/setup', text: 'setup.title', note: 'setup.tile', group: 'masterData' }],
    [me.roles.some((r) => r === 'HrAdmin' || r === 'HrHead' || r === 'Payroll'), { path: '/data-check', text: 'flaw.title', note: 'flaw.tile', group: 'peopleOrg' }],
    [keeps, { path: '/company', text: 'co.title', note: 'co.note', group: 'system' }],
    [keeps, { path: '/accounts', text: 'accounts', note: 'accountsNote', group: 'system' }],
    [keeps, { path: '/integration', text: 'int.title', note: 'int.note', group: 'system' }],
    [keeps || me.roles.includes('Auditor'), { path: '/audit', text: 'audit.title', note: 'audit.note', group: 'system' }],
    [keeps, { path: '/system', text: 'sys.title', note: 'sys.note', group: 'system' }],
  ];
  return all.filter(([allowed, { area }]) => allowed && !(area && me.off.includes(area))).map(([, section]) => section);
}

export function LanguageChoice() {
  const { language, setLanguage, t } = useI18n();
  return (
    <select aria-label={t('language')} value={language} onChange={(event) => setLanguage(event.target.value as Language)}>
      {languageNames.map((l) => <option key={l.code} value={l.code}>{l.name}</option>)}
    </select>
  );
}

export function App() {
  const me = useApi<Me>('/me', !!session.token);
  useFreshNames();
  if (!session.token) return <SignIn />;
  return <Loaded query={me}>{(user) => <Shell me={user} />}</Loaded>;
}

function Shell({ me }: { me: Me }) {
  const { t } = useI18n();
  const { pathname } = useLocation();
  const cameBack = useNavigationType() === 'POP';
  // A new page starts at its top. Going back keeps the place where the person was.
  useEffect(() => { if (!cameBack) window.scrollTo(0, 0); }, [pathname, cameBack]);
  const [isNarrow, setNarrow] = useKept('menuNarrow', false);
  const [isMenuOpen, setMenuOpen] = useState(false);
  const [asking, setAsking] = useState(false);
  const sections = sectionsFor(me);
  const open = new Set(sections.map((s) => s.path));
  // The longest path first: /training-admin is not /training.
  const area = sections.filter((s) => pathname === s.path || pathname.startsWith(s.path + '/')).sort((a, b) => b.path.length - a.path.length)[0]?.area;
  const grants = me.grants.filter((g) => g.area === area && !me.roles.includes(g.role));
  return (
    <div className={isNarrow ? 'shell narrow' : 'shell'}>
      <Bar me={me} sections={sections} asking={asking} onAsk={() => setAsking(!asking)} onMenu={() => (matchMedia('(max-width: 800px)').matches ? setMenuOpen(!isMenuOpen) : setNarrow(!isNarrow))} />
      <Menu sections={sections} isNarrow={isNarrow} isOpen={isMenuOpen} onClose={() => setMenuOpen(false)} />
      <main>
        {grants.length > 0 && !grants.some((g) => g.canChange) && <p className="notice">{t('viewOnly')}</p>}
        <Routes>
          <Route path="/" element={<Home me={me} sections={sections} />} />
          <Route path="/matters" element={<Matters />} />
          <Route path="/approvals" element={<Approvals me={me} />} />
          <Route path="/approvals/:id" element={<ApprovalPage />} />
          {open.has('/employees') && <Route path="/employees" element={<Employees me={asIn(me, 'employees')} isPart={isPartHrIn(me, 'employees')} canHire={isPartHrIn(me, 'employees', true)} />} />}
          {open.has('/employees') && (rolesIn(me, 'employees').includes('HrAdmin') || isPartHrIn(me, 'employees', true)) && <Route path="/employees/new" element={<NewEmployee />} />}
          {open.has('/person-form') && <Route path="/person-form" element={<PersonFormSetup />} />}
          {open.has('/employees') && isHrIn(me, 'employees') && <Route path="/employees/exits" element={<ExitsPage />} />}
          {open.has('/employees') && <Route path="/employees/:id" element={<EmployeePage me={me} />} />}
          {open.has('/change') && <Route path="/change" element={<ChangeRequest />} />}
          {open.has('/interviews') && <Route path="/interviews" element={<Interviews />} />}
          {open.has('/recruitment') && <Route path="/recruitment" element={<Recruitment me={asIn(me, 'recruitment')} />} />}
          {open.has('/recruitment') && <Route path="/recruitment/:id" element={<RequisitionPage me={asIn(me, 'recruitment')} />} />}
          {open.has('/recruitment') && <Route path="/applications/:id" element={<ApplicationPage me={asIn(me, 'recruitment')} />} />}
          {open.has('/recruitment') && <Route path="/applications/:id/letter" element={<LetterPage />} />}
          {open.has('/leave') && <Route path="/leave" element={<Leave me={asIn(me, 'leave')} isPart={isPartHrIn(me, 'leave')} canAdjust={isPartHrIn(me, 'leave', true)} />} />}
          {open.has('/attendance') && <Route path="/attendance" element={<AttendancePage me={asIn(me, 'attendance')} isPart={isPartHrIn(me, 'attendance')} />} />}
          {open.has('/time-setup') && <Route path="/time-setup" element={<TimeSetupPage canEdit={rolesIn(me, 'attendance').includes('HrAdmin')} />} />}
          {open.has('/pay') && <Route path="/pay" element={<Pay me={asIn(me, 'payroll')} />} />}
          <Route path="/pay/:id" element={<PayslipPage me={asIn(me, 'payroll')} />} />
          {open.has('/benefits') && <Route path="/benefits" element={<Benefits me={asIn(me, 'benefits')} />} />}
          {open.has('/raises') && <Route path="/raises" element={<Raises me={asIn(me, 'payroll')} />} />}
          {open.has('/loans') && <Route path="/loans" element={<Loans me={asIn(me, 'loans')} />} />}
          {open.has('/expenses') && <Route path="/expenses" element={<Expenses me={asIn(me, 'expenses')} />} />}
          {open.has('/payroll') && <Route path="/payroll/extras/:id" element={<ExtraPage me={asIn(me, 'payroll')} />} />}
          {(open.has('/payroll') || open.has('/pay')) && <Route path="/payroll/fund/:id" element={<FundPage me={asIn(me, 'payroll')} />} />}
          {open.has('/payroll') && <Route path="/payroll/settlements/:id" element={<SettlementPage me={asIn(me, 'payroll')} />} />}
          {open.has('/payroll') && <Route path="/payroll" element={<Payroll me={asIn(me, 'payroll')} />} />}
          {open.has('/payroll') && <Route path="/payroll/:id" element={<RunPage me={asIn(me, 'payroll')} />} />}
          {open.has('/pay-setup') && <Route path="/pay-setup" element={<PaySetupPage canEdit={rolesIn(me, 'payroll').includes('Payroll')} />} />}
          {open.has('/performance') && <Route path="/performance" element={<Performance me={asIn(me, 'performance')} />} />}
          {open.has('/performance') && <Route path="/performance/goals/:cycleId/:employmentId" element={<GoalsPage />} />}
          {open.has('/performance') && <Route path="/performance/reviews/:id" element={<ReviewPage />} />}
          {open.has('/skills') && <Route path="/skills" element={<Skills me={asIn(me, 'performance')} />} />}
          {open.has('/training') && <Route path="/training" element={<Training me={asIn(me, 'training')} />} />}
          {open.has('/training') && <Route path="/training/learn/:id" element={<LearnPage />} />}
          {open.has('/training') && <Route path="/training/exam/:id" element={<ExamPage />} />}
          <Route path="/training/results/:id" element={<ResultPage />} />
          <Route path="/training/certificates/:id" element={<CertificatePage />} />
          {open.has('/engagement') && <Route path="/engagement" element={<Engagement me={asIn(me, 'engagement')} />} />}
          <Route path="/engagement/surveys/:id" element={<SurveyPage />} />
          <Route path="/engagement/surveys/:id/results" element={<SurveyResultsPage me={asIn(me, 'engagement')} />} />
          <Route path="/engagement/events/:id" element={<EventPage />} />
          <Route path="/engagement/cases/:id" element={<CasePage />} />
          <Route path="/analytics" element={<Analytics me={asIn(me, 'analytics')} />} />
          <Route path="/helpdesk" element={<Helpdesk me={asIn(me, 'helpdesk')} />} />
          <Route path="/helpdesk/tickets/:id" element={<TicketPage me={me} />} />
          <Route path="/helpdesk/articles/:id" element={<ArticlePage />} />
          <Route path="/documents" element={<Documents me={asIn(me, 'documents')} />} />
          <Route path="/letters/print" element={<LettersPrintPage />} />
          <Route path="/letters/:id" element={<IssuedLetterPage />} />
          {open.has('/documents-admin') && <Route path="/documents-admin" element={<DocumentsAdmin me={asIn(me, 'documents')} />} />}
          {open.has('/assets') && <Route path="/assets" element={<Assets />} />}
          {open.has('/assets-admin') && <Route path="/assets-admin" element={<AssetsAdmin me={asIn(me, 'assets')} />} />}
          {open.has('/assets-admin') && <Route path="/assets-admin/labels" element={<AssetLabels />} />}
          {open.has('/assets-admin') && <Route path="/assets-admin/count" element={<AssetCount />} />}
          {open.has('/assets-admin') && <Route path="/assets-admin/:id" element={<AssetPage />} />}
          {open.has('/compliance') && <Route path="/compliance" element={<Compliance me={asIn(me, 'compliance')} />} />}
          {open.has('/compliance') && <Route path="/compliance/contractors/:id" element={<ContractorPage />} />}
          {open.has('/compliance') && <Route path="/compliance/tasks/:id" element={<DutyTaskPage />} />}
          {open.has('/compliance') && <Route path="/compliance/incidents/:id" element={<IncidentPage />} />}
          {open.has('/compliance') && <Route path="/compliance/cases/:id" element={<DisciplinePage />} />}
          {open.has('/engagement-admin') && <Route path="/engagement-admin" element={<EngagementAdmin me={asIn(me, 'engagement')} />} />}
          {open.has('/engagement-admin') && <Route path="/engagement-admin/surveys/:id" element={<SurveyEditPage />} />}
          {open.has('/training-admin') && <Route path="/training-admin" element={<TrainingAdmin />} />}
          {open.has('/training-admin') && <Route path="/training-admin/courses/:id" element={<CoursePage />} />}
          {open.has('/exams') && <Route path="/exams" element={<Exams />} />}
          {open.has('/exams') && <Route path="/exams/:id" element={<ExamAdminPage />} />}
          {/* Whoever approves them reads them too, whatever the role. */}
          <Route path="/training-admin/versions/:id" element={<VersionPage />} />
          <Route path="/exams/versions/:id" element={<ExamVersionPage />} />
          {open.has('/performance-setup') && <Route path="/performance-setup" element={<PerformanceSetupPage />} />}
          {open.has('/tasks') && <Route path="/tasks" element={<Tasks me={asIn(me, 'employees')} />} />}
          {open.has('/jobs') && <Route path="/jobs" element={<Jobs />} />}
          {open.has('/organisation') && <Route path="/organisation" element={<Organisation me={asIn(me, 'organization')} />} />}
          {open.has('/workflow') && <Route path="/workflow" element={<Workflow me={asIn(me, 'workflow')} />} />}
          <Route path="/policies" element={<Policies me={asIn(me, 'policies')} />} />
          <Route path="/policies/:id" element={<PolicyPage me={asIn(me, 'policies')} />} />
          {isHrIn(me, 'policies') && <Route path="/policies/:id/edit" element={<PolicyEditPage me={asIn(me, 'policies')} />} />}
          {open.has('/ai') && <Route path="/ai" element={<AiControl me={asIn(me, 'assistant')} />} />}
          {open.has('/custom-fields') && <Route path="/custom-fields" element={<CustomFields />} />}
          {open.has('/setup') && <Route path="/setup" element={<SetupPage open={open} />} />}
          {open.has('/data-check') && <Route path="/data-check" element={<DataCheckPage />} />}
          {open.has('/company') && <Route path="/company" element={<CompanyPage />} />}
          {open.has('/accounts') && <Route path="/accounts" element={<Accounts />} />}
          {open.has('/integration') && <Route path="/integration" element={<Integration />} />}
          {open.has('/audit') && <Route path="/audit" element={<AuditPage />} />}
          {open.has('/system') && <Route path="/system" element={<SystemPage />} />}
          <Route path="/security" element={<MySecurityPage />} />
          <Route path="*" element={<Page title={t('pageMissing')}><Link to="/">{t('home')}</Link></Page>} />
        </Routes>
      </main>
      {asking && <Assistant onClose={() => setAsking(false)} />}
    </div>
  );
}
