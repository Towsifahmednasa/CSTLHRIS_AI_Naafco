import { useQuery } from '@tanstack/react-query';

const tokenKey = 'token';

export const session = {
  get token() {
    return sessionStorage.getItem(tokenKey);
  },
  start: (token: string) => sessionStorage.setItem(tokenKey, token),
  end() {
    sessionStorage.clear();
    location.assign('/');
  },
};

export class ApiError extends Error {
  constructor(readonly status: number, readonly code: string, detail?: string) {
    super(detail ?? code);
  }
}

async function request(method: string, path: string, body?: unknown, headers: Record<string, string> = {}): Promise<Response> {
  const isForm = body instanceof FormData;
  let response: Response;
  try {
    response = await fetch('/api/v1' + path, {
      method,
      headers: {
        'Accept-Language': document.documentElement.lang, // names of units, jobs and reasons come in this language
        ...(session.token && { Authorization: `Bearer ${session.token}` }),
        ...(body !== undefined && !isForm && { 'Content-Type': 'application/json' }),
        ...headers,
      },
      body: body === undefined ? undefined : isForm ? body : JSON.stringify(body),
    });
  } catch {
    throw new ApiError(0, 'offline');
  }
  if (response.status === 401 && session.token) session.end();
  if (!response.ok) {
    const answer = await response.json().catch(() => null);
    throw new ApiError(response.status, answer?.code ?? 'unknown', answer?.detail);
  }
  return response;
}

const send = async <T>(...call: Parameters<typeof request>) => (await (await request(...call)).json()) as T;

const endings: Record<string, string> = { 'application/pdf': '.pdf', 'image/png': '.png', 'image/jpeg': '.jpg', 'text/csv': '.csv', 'text/csv;charset=utf-8': '.csv', 'text/csv; charset=utf-8': '.csv', 'application/vnd.openxmlformats-officedocument.spreadsheetml.sheet': '.xlsx' };

/** Saves a file. A plain link would not carry the sign-in. */
export async function download(path: string, name: string, body?: unknown) {
  const file = await (await request(body === undefined ? 'GET' : 'POST', path, body)).blob();
  const url = URL.createObjectURL(file);
  Object.assign(document.createElement('a'), { href: url, download: name.includes('.') ? name : name + (endings[file.type] ?? '') }).click();
  setTimeout(() => URL.revokeObjectURL(url), 60_000);
}

/** An address for a picture or a PDF on this page. The caller gives it back with URL.revokeObjectURL. */
export const fileUrl = async (path: string) => URL.createObjectURL(await (await request('GET', path)).blob());

/** The same for a picture that may not be there. */
export const pictureUrl = async (path: string) => { const blob = await (await request('GET', path)).blob(); return blob.size > 0 ? URL.createObjectURL(blob) : null; };

export const api = {
  get: <T>(path: string) => send<T>('GET', path),
  post: <T>(path: string, body: unknown, headers?: Record<string, string>) => send<T>('POST', path, body, headers),
  put: <T>(path: string, body: unknown) => send<T>('PUT', path, body),
  remove: <T>(path: string) => send<T>('DELETE', path),
};

/** @param every asks again after so many seconds, for what others change. */
export function useApi<T>(path: string, enabled = true, every?: number) {
  return useQuery({ queryKey: [path], queryFn: () => api.get<T>(path), enabled, refetchInterval: every && every * 1000 });
}

export type Role = 'HrAdmin' | 'HrHead' | 'Payroll' | 'TrainingManager' | 'CaseHandler' | 'HelpdeskAgent' | 'AssetManager' | 'ComplianceOfficer' | 'Management' | 'Auditor' | 'Administrator';
export type EventType = 'Hire' | 'Rehire' | 'Transfer' | 'Promotion' | 'ManagerChange' | 'Confirmation' | 'ProbationExtension' | 'Separation';
export type StatusEvent = 'Confirmation' | 'ProbationExtension' | 'Separation';

export type AreaKey = 'employees' | 'organization' | 'policies' | 'workflow' | 'leave' | 'attendance' | 'payroll' | 'loans' | 'benefits' | 'expenses' | 'recruitment' | 'performance' | 'training' | 'engagement'
  | 'helpdesk' | 'assets' | 'documents' | 'compliance' | 'analytics' | 'assistant';
/** Limited: only for the people of one part of the company. */
export type Grant = { area: AreaKey; role: Role; canChange: boolean; isLimited?: boolean };
export type Me = {
  userId: string; displayName: string; employmentId: string | null; company: string; currency: string; roles: Role[]; isManager: boolean;
  /** From the company's own roles. Each counts in its area only. */
  grants: Grant[]; /** Parts that the company has switched off. */ off: AreaKey[];
};

/** Every role that counts for this person in this part of the program. */
export const rolesIn = (me: Me, area: AreaKey): Role[] => [...new Set([...me.roles, ...me.grants.filter((g) => g.area === area && !g.isLimited).map((g) => g.role)])];
/** The person as the pages of one area see them. */
export const asIn = (me: Me, area: AreaKey): Me => ({ ...me, roles: rolesIn(me, area) });
/** HR for a part of the company only: such a person sees and enters for these people, and no settings. */
export const isPartHrIn = (me: Me, area: AreaKey, toEnter = false) => me.grants.some((g) => g.area === area && g.isLimited && (!toEnter || (g.canChange && g.role === 'HrAdmin')));
export const isHrIn = (me: Me, area: AreaKey) => rolesIn(me, area).some((r) => r === 'HrAdmin' || r === 'HrHead');
export type Account = {
  id: string; userName: string; displayName: string; employmentId: string | null; employee: string | null; roles: Role[]; customRoleIds: string[];
  isActive: boolean; isLocked: boolean; lastSignInAt: string | null; hasSecondStep: boolean; hasSso: boolean;
};
export type Audience = 'Everyone' | 'Managers' | 'Hr';
export type PolicyRow = {
  id: string; code: string; title: string; audience: Audience; needsConfirmation: boolean; isRetired: boolean; isConfirmed: boolean;
  current: { id: string; number: number; effectiveFrom: string; fileName: string } | null;
};
export type Policy = {
  id: string; code: string; title: string; titleBn: string | null; audience: Audience; needsConfirmation: boolean; isRetired: boolean;
  versions: { id: string; number: number; fileName: string; effectiveFrom: string; publishedAt: string | null; publishedByName: string | null; confirmed: number }[];
};
export type PolicyText = {
  id: string; policyId: string; number: number; fileName: string; effectiveFrom: string; publishedAt: string | null; passages: { page: number; text: string }[];
};
export type Control = {
  isSetUp: boolean; model: string; embeddingModel: string; questionsPerDay: number; tokensPerDay: number;
  questions: number; people: number; failed: number; drafts: number; tokens: number; medianMilliseconds: number; good: number; bad: number;
  comments: { at: string; rating: 'Good' | 'Bad' | null; comment: string; agents: string[] }[];
  agents: { key: string; id: string; tools: string[]; isEnabled: boolean; extraInstructions: string | null; questions: number }[];
  lastCheck: { at: string; byName: string; model: string; results: { case: string; passed: boolean; question: string; answer: string }[] } | null;
};
export type Colleague = { id: string; fullName: string; position: string };
export type UnitKind = 'Company' | 'LegalEntity' | 'BusinessUnit' | 'Division' | 'Department' | 'Section';
export type ListKind = 'Location' | 'CostCentre' | 'JobFamily';
type UnitPlace = { kind: UnitKind; parentId: string | null; locationId: string | null; costCentreId: string | null; headPositionId: string | null; isActive: boolean };
export type Department = UnitPlace & { id: string; code: string; name: string };
export type UnitData = UnitPlace & { name: string; nameBn: string | null };
export type PositionData = {
  title: string; titleBn: string | null; departmentId: string; gradeId: string; approvedHeadcount: number; jobFamilyId: string | null; reportsToId: string | null; isActive: boolean; more?: Record<string, unknown> | null;
};
export type OrgDetail<T> = {
  id: string; code: string; data: T; versions: { effectiveFrom: string; madeByName: string; madeAt: string; problem: string | null; isPlanned: boolean; data: T }[];
};
export type Planned = { subjectId: string; isUnit: boolean; code: string; name: string; effectiveFrom: string; madeByName: string; problem: string | null };
export type ListEntry = { id: string; kind: ListKind; code: string; name: string; nameEn: string; nameBn: string | null; isActive: boolean; more?: Record<string, unknown> | null; };
export type PlanLine = { positionId: string; headcount: number; note: string | null };
export type Grade = { id: string; code: string; name: string; rank: number; nameEn: string; nameBn: string | null };
export type Position = {
  id: string; code: string; title: string; departmentId: string; department: string; grade: string; gradeRank: number;
  approvedHeadcount: number; jobFamilyId: string | null; reportsToId: string | null; isActive: boolean;
  more?: { weeklyHours: number | null; workPlace: ContractTerms['workPlace']; probationMonths: number | null; description: string | null };
};
export type Holders = { positionId: string; today: number; taken: number };
export type Reason = { id: string; event: EventType; code: string; name: string; nameEn: string; nameBn: string | null };
export type EmployeeRow = {
  hireDate: string; photoId: string | null;
  id: string; employeeNo: string; fullName: string; positionId: string; position: string; department: string; grade: string;
  managerId: string | null; manager: string | null; lastDay: string | null;
};
export type EmployeePage = { total: number; page: number; pageSize: number; items: EmployeeRow[] };
export type Assignment = {
  effectiveFrom: string; effectiveTo: string | null; event: EventType; reasonCode: string; positionId: string; position: string;
  department: string; grade: string; managerId: string | null; manager: string | null;
};
export type Employee = {
  id: string; employeeNo: string; fullName: string; email: string | null; phone: string | null; hireDate: string; asOf: string;
  photoId: string | null; assignment: Assignment | null; history: Assignment[]; status: EmployeeStatus; probationUntil: string | null; confirmedOn: string | null; lastDay: string | null;
  canSeePrivate: boolean; isHrHere: boolean; mayEnter: boolean; contracts: Contract[]; events: { event: StatusEvent; date: string; until: string | null; reasonCode: string; requestId: string; noticeOn: string | null }[];
  work: WorkDetails; otherManager: string | null; hrPartner: string | null; retiresOn: string | null; paperEndsOn: string | null; mayReturn: boolean | null; mayReturnNote: string | null;
};
export const exitCauses = ['Pay', 'Growth', 'Manager', 'Workload', 'WorkContent', 'Team', 'Conditions', 'Commute', 'Family', 'Health', 'Study', 'OtherOffer', 'Abroad', 'Other'] as const;
export const exitTopics = ['Work', 'Manager', 'Pay', 'Growth', 'Team', 'Conditions'] as const;
export type ExitCause = (typeof exitCauses)[number];
export type ExitTopic = (typeof exitTopics)[number];
export type ExitAnswers = {
  main: ExitCause; others: ExitCause[]; ratings: Partial<Record<ExitTopic, number>>; wouldRecommend: boolean | null; wouldReturn: boolean | null; nextEmployer: string | null; liked: string | null; toImprove: string | null; other: string | null;
};
export type ExitTalk = { lastDay: string | null; answers: ExitAnswers | null; heldOn: string | null; byName: string | null; canWrite: boolean };
export type ExitSummary = {
  left: number; held: number; onFile: { name: string; count: number }[]; causes: { cause: ExitCause; main: number; others: number }[]; ratings: { topic: ExitTopic; average: number | null }[]; recommend: number | null; return: number | null;
  departments: { department: string; left: number; held: number; main: ExitCause | null }[]; missing: { id: string; fullName: string; lastDay: string }[];
};
export type EmployeeStatus = 'NotStarted' | 'Probation' | 'Employed' | 'Leaving' | 'Left';
export type EmploymentType = 'Permanent' | 'FixedTerm' | 'Temporary' | 'Intern';
export type ContractTerms = {
  number: string | null; signedOn: string | null; category: 'Management' | 'Officer' | 'Staff' | 'Worker' | null; workPlace: 'OnSite' | 'Hybrid' | 'Remote' | 'Field' | null; weeklyHours: number | null;
  fullTimePercent: number | null; companyNoticeDays: number | null; employeeNoticeDays: number | null; mayWorkElsewhere: boolean; hasNonCompete: boolean;
};
export type Contract = { id: string; type: EmploymentType; from: string; until: string | null; note: string | null; terms: ContractTerms | null };
export type WorkDetails = {
  workEmail: string | null; workPhone: string | null; extension: string | null; building: string | null; floor: string | null; desk: string | null; seniorityFrom: string | null;
  otherManagerId: string | null; hrPartnerId: string | null;
};
export type FieldUse = 'Optional' | 'Required' | 'Hidden';
export type PersonForm = Record<string, FieldUse>;
export type EmergencyContact = { name: string; relation: string | null; phone: string };
export type Personal = {
  fullName: string; fullNameBn: string | null; email: string | null; phone: string | null; dateOfBirth: string | null; gender: 'Female' | 'Male' | 'Other' | null;
  maritalStatus: 'Single' | 'Married' | 'Divorced' | 'Widowed' | null; bloodGroup: string | null; nationalId: string | null; nationality: string | null;
  fatherName: string | null; motherName: string | null; presentAddress: string | null; permanentAddress: string | null; emergencyContacts: EmergencyContact[];
  title: string | null; givenName: string | null; familyName: string | null; knownAs: string | null; birthPlace: string | null; birthCountry: string | null; secondNationality: string | null;
  religion: string | null; disability: string | null; marriedSince: string | null; preferredLanguage: string | null; privateEmail: string | null; secondPhone: string | null;
  presentArea: string | null; presentDistrict: string | null; presentPostCode: string | null; presentCountry: string | null;
  permanentArea: string | null; permanentDistrict: string | null; permanentPostCode: string | null; permanentCountry: string | null;
  family: object[]; papers: object[]; education: object[]; earlierJobs: object[]; languages: object[];
};
export type DocumentKind = 'Contract' | 'Identity' | 'Certificate' | 'Medical' | 'Letter' | 'Other';
export type EmployeeDocument = {
  id: string; kind: DocumentKind; title: string; fileName: string; expiresOn: string | null; isShared: boolean; addedByName: string; addedAt: string;
};
export type Due = { employmentId: string; fullName: string; kind: 'Probation' | 'Contract' | 'LastDay' | 'Document' | 'Paper' | 'Retirement'; date: string; title: string | null };
export type StatusChange = { employmentId: string; event: StatusEvent; date: string; until: string | null; reasonCode: string; note: string | null; noticeOn?: string | null };
export type FieldChange = { field: keyof Personal; before: Personal[keyof Personal]; after: Personal[keyof Personal] };
export type RequestStatus = 'Pending' | 'Returned' | 'Rejected' | 'Approved' | 'Withdrawn';
export type RequestRow = {
  id: string; transactionType: TransactionType; subjectName: string; requestedByName: string; requestedAt: string; status?: RequestStatus;
  dueAt?: string | null; forName?: string | null; payloadHash?: string; /** The content, where one line says all that there is to decide. */ short?: unknown; waitingFor?: { role: Role | null; name: string | null }[];
};
export type Delegation = {
  id: string; fromName: string; toName: string; start: string; end: string; note: string | null; madeByName: string; withRoles: boolean; isRunning: boolean; canStop: boolean;
};
export type News = { unread: number; items: { id: string; kind: string; topic: string; name: string; link: string; at: string; isRead: boolean }[] };
export type Job = { position: string; department: string; grade: string; manager: string | null };
export type Change = {
  employmentId: string; event: EventType; newPositionId: string; newManagerId: string | null; effectiveFrom: string; reasonCode: string; note?: string | null;
};
export type RequestStep = {
  id: string; decidedForName: string | null; dueAt: string | null; revision: number; order: number; approverRole: Role | null; approverName: string | null;
  state: 'Waiting' | 'Active' | 'Approved' | 'Returned' | 'Rejected' | 'Skipped';
  decidedByName: string | null; decidedAt: string | null; comment: string | null;
};
export type RequestDetail = {
  id: string; subjectName: string; status: RequestStatus; revision: number; requestedByName: string;
  requestedAt: string; payloadHash: string; isMine: boolean; canDecide: boolean; decideFor: string | null; canWithdraw: boolean; canReassign: boolean;
  events: { kind: 'Reminded' | 'Escalated' | 'Reassigned' | 'ApproverLeft' | 'Withdrawn'; at: string; byName: string; from: string | null; to: string | null; comment: string | null }[];
  steps: RequestStep[]; subjectId: string;
} & (
  | { transactionType: 'employee.confirmation' | 'employee.probationextension' | 'employee.separation';
      payload: { status: StatusChange; job: Job; hireDate: string; probationUntil: string | null; reports: string[] } }
  | { transactionType: 'employee.profile'; payload: { changes: FieldChange[] } }
  | { transactionType: 'employee.transfer' | 'employee.promotion' | 'employee.managerchange'; payload: { change: Change; before: Job; after: Job } }
  | { transactionType: 'leave.request'; payload: LeavePayload }
  | { transactionType: 'leave.encashment'; payload: { leaveTypeId: string; leaveType: string; leaveTypeBn: string | null; year: number; days: number; balanceAfter: number; note: string | null } }
  | { transactionType: 'attendance.correction'; payload: { date: string; oldIn: string | null; oldOut: string | null; in: string; out: string; reason: string } }
  | { transactionType: 'attendance.swap'; payload: { partner: string; days: { date: string; askerShift: string | null; partnerShift: string | null }[]; note: string | null; warnings: RosterWarning[] } }
  | { transactionType: 'attendance.comp'; payload: { date: string; holiday: string | null; in: string | null; out: string | null; worked: number; days: number; reason: string } }
  | { transactionType: 'attendance.overtime'; payload: { date: string; in: string | null; out: string | null; worked: number; minutes: number; reason: string } }
  | { transactionType: 'pay.salary'; payload: { reason: string; changes: SalaryChange[] } }
  | { transactionType: 'payroll.run'; payload: RunPayload }
  | { transactionType: 'payroll.reversal'; payload: { month: string; people: number; net: number; currency: string; reason: string } }
  | { transactionType: 'payroll.extra'; payload: ExtraPayload }
  | { transactionType: 'payroll.settlement'; payload: { sheet: SettlementSheet; net: number; note: string | null } }
  | { transactionType: 'loan.request'; payload: LoanPayload }
  | { transactionType: 'travel.request'; payload: TripPayload }
  | { transactionType: 'expense.claim'; payload: ClaimPayload }
  | { transactionType: 'performance.goals'; payload: GoalsPayload }
  | { transactionType: 'performance.results'; payload: ResultsPayload }
  | { transactionType: 'performance.improvement'; payload: { reason: string; support: string | null; from: string; to: string; steps: PlanStep[] } }
  | { transactionType: 'training.content'; payload: { versionId: string; course: string; version: number; effectiveFrom: string; mustRepeat: boolean; note: string | null; items: string[] } }
  | { transactionType: 'training.exam'; payload: { versionId: string; exam: string; course: string | null; version: number; questions: number; marks: number; passPercent: number; minutes: number; attempts: number; wrongPercent: number } }
  | { transactionType: 'asset.request'; payload: { category: string; categoryBn: string | null; reason: string; neededBy: string | null; inStock: number; hasNow: string[] } }
  | { transactionType: 'discipline.decision';
      payload: { number: string; notice: string; noticedOn: string | null; answer: string | null; hearingAt: string | null; hearingNotes: string | null; outcome: DisciplineOutcome; reason: string; earlierWarnings: number } }
  | { transactionType: 'recruitment.requisition'; payload: RequisitionPayload }
  | { transactionType: 'recruitment.offer'; payload: OfferPayload }
);
export type TransactionType = RequestDetail['transactionType'];

export type LeavePayload = {
  leaveTypeId: string; leaveType: string; leaveTypeBn: string | null; isPaid: boolean; from: string; to: string; isHalfDay: boolean; days: number; balanceAfter: number | null;
  reason: string; documentId: string | null; alsoAway: number; teamSize?: number; isMany?: boolean; more?: Record<string, unknown> | null; standIn?: string | null;
};
export type LeaveKind = {
  id: string; code: string; name: string; isLimited: boolean; isPaid: boolean; allowsHalfDay: boolean; documentAfterDays: number | null; noticeDays: number; encashLimit: number;
};
export type LeaveBalance = {
  leaveTypeId: string; code: string; name: string; isLimited: boolean; given: number; taken: number; encashed: number; pending: number; balance: number;
};
export type LeaveRow = {
  id: string; employmentId: string; employee: string; leaveTypeId: string; type: string; from: string; to: string; isHalfDay: boolean; days: number; requestId: string;
  returnedOn: string | null; hasDocument: boolean; status: RequestStatus | 'Cancelled'; reason: string | null; canCancel: boolean; canReturn: boolean;
};
export type DayStatus = 'Upcoming' | 'Working' | 'Present' | 'Absent' | 'MissingPunch' | 'OnLeave' | 'Holiday' | 'WeeklyOff';
export type AttendanceDay = {
  date: string; status: DayStatus; shift: string | null; shiftStart: string | null; shiftEnd: string | null; in: string | null; out: string | null; isCorrected: boolean;
  holiday: string | null; leaveType: string | null; leave: number; isLeavePaid: boolean; workedMinutes: number; lateMinutes: number; earlyMinutes: number;
  overtimeMinutes: number; countedOvertime: number;
};
export type AttendanceTotals = {
  workDays: number; present: number; late: number; lateMinutes: number; earlyOut: number; absent: number; paidLeave: number; unpaidLeave: number; missingPunch: number;
  freeDaysWorked: number; workedMinutes: number; overtimeMinutes: number; countedOvertime: number;
};
export type AttendanceMonth = { id: string; fullName: string; employeeNo: string; days: AttendanceDay[]; totals: AttendanceTotals; isClosed: boolean };
type PersonRow = { id: string; employeeNo: string; fullName: string; department: string };
export type DayRow = PersonRow & { day: AttendanceDay };
export type SummaryRow = PersonRow & { totals: AttendanceTotals };
export type BalanceRow = PersonRow & { balances: LeaveBalance[] };
export type RosterRow = {
  id: string; employeeNo: string; fullName: string; canEdit: boolean; days: { date: string; isUsual: boolean; isAway: boolean; shiftId: string | null }[];
};
export type WebPunch = 'Off' | 'Anywhere' | 'AtSites';
export type WeekDay = 'Sunday' | 'Monday' | 'Tuesday' | 'Wednesday' | 'Thursday' | 'Friday' | 'Saturday';
export type TimeSettings = { weeklyOff: WeekDay[]; defaultShiftId: string; webPunch: WebPunch; startsOn: string | null; overtimeNeedsApproval: boolean; wantsPhoto: boolean; photoDays: number; roster: RosterRules };
export type RosterRules = {
  minRestHours: number; maxDaysInRow: number; teamAwayPercent: number; allowsSwap: boolean; givesComp: boolean; compHalfHours: number; compFullHours: number;
  needs: { departmentId: string; shiftId: string; day: WeekDay | null; people: number }[] | null;
};
export type RosterWarning = { kind: 'Rest' | 'InRow' | 'TooFew' | 'Away'; date: string; employee: string | null; department: string | null; shift: string | null; value: number; limit: number };
export type ShiftSwap = { id: string; isMine: boolean; with: string; date: string; otherDate: string; note: string | null; state: 'Asked' | 'Declined' | 'Withdrawn' | 'Pending' | 'Returned' | 'Rejected' | 'Approved' };
export type Shift = {
  id: string; code: string; name: string; nameEn: string; nameBn: string | null; start: string; end: string; breakMinutes: number; graceMinutes: number;
  overtimeAfterMinutes: number; isActive: boolean;
};
export type LeaveRules = {
  name: string; nameBn: string | null; daysPerYear: number | null; carryForwardLimit: number; isPaid: boolean; countsEveryDay: boolean; allowsHalfDay: boolean;
  accrual: 'Yearly' | 'Monthly'; afterMonths: number; maxAtOnce: number | null; noticeDays: number; documentAfterDays: number | null; encashLimit: number;
  onlyThroughHr: boolean; isActive: boolean;
};
export type WorkSite = { id: string; name: string; latitude: number; longitude: number; radiusMetres: number; isActive: boolean };
export type ClockDevice = { id: string; code: string; name: string; isActive: boolean; lastSeenAt: string | null };
export type TimeSetup = {
  settings: TimeSettings; shifts: Shift[]; holidays: { id: string; date: string; name: string }[]; leaveTypes: { id: string; code: string; rules: LeaveRules }[];
  sites: WorkSite[]; devices: ClockDevice[];
};

export type ComponentKind = 'Earning' | 'Deduction' | 'EmployerCost';
export type ComponentUse =
  | 'None' | 'Basic' | 'Overtime' | 'Absence' | 'UnpaidLeave' | 'LeaveDays' | 'Arrears' | 'Tax' | 'Fund' | 'EmployerFund' | 'Loan' | 'Expense' | 'Benefit' | 'EmployerBenefit' | 'PaidBefore';
export type ComponentRules = {
  name: string; nameBn: string | null; kind: ComponentKind; isTaxable: boolean; account: string | null; creditAccount: string | null; isActive: boolean;
};
export type PayComponent = { id: string; code: string; use: ComponentUse; name: string; rules: ComponentRules };
export type LineMethod = 'PercentOfGross' | 'PercentOfBasic' | 'Fixed' | 'Rest';
export type StructureLine = { componentId: string; method: LineMethod; value: number };
export type PayStructure = { id: string; code: string; name: string; nameEn: string; nameBn: string | null; lines: StructureLine[]; isActive: boolean };
export type TaxCategory = 'General' | 'WomanOrSenior' | 'DisabledOrThirdGender' | 'FreedomFighter' | 'NonResident';
export type TaxRules = {
  freeAmounts: Partial<Record<TaxCategory, number>>; extraForDisabledChild: number; bands: { width: number | null; percent: number }[]; exemptDivisor: number; exemptCap: number;
  minimumTax: number; rebateIncomePercent: number; rebateInvestmentPercent: number; rebateCap: number; nonResidentPercent: number;
};
export type PaySettings = {
  currency: string; daysInMonth: number; absenceBase: 'Basic' | 'Gross'; leavePayBase: 'Basic' | 'Gross'; lateDaysPerAbsence: number; overtimeHours: number; overtimeFactor: number;
  fundPercent: number; employerFundPercent: number; taxYearStart: number; withholdsTax: boolean; bigChangePercent: number; maxDeductionPercent: number;
  netAccount: string | null; companyBankAccount: string | null;
};
export type PaySetup = {
  settings: PaySettings; components: PayComponent[]; structures: PayStructure[]; bands: { gradeId: string; lowest: number; highest: number }[];
  taxTables: { year: number; rules: TaxRules }[]; bank: BankFormat;
};
export type BankField = 'Serial' | 'EmployeeNo' | 'Name' | 'AccountName' | 'AccountNo' | 'BankName' | 'Branch' | 'RoutingNo' | 'SwiftCode' | 'Amount' | 'Currency' | 'Reference' | 'FromAccount' | 'Date' | 'Text';
export type BankFormat = { kind: 'Excel' | 'Csv'; separator: string; hasHeadings: boolean; dateFormat: string; columns: { field: BankField; heading: string; text: string | null }[] };
export type SecondAccount = { bankName: string; branch: string | null; routingNo: string | null; accountNo: string; accountName: string | null; amount: number | null; percent: number | null };
export type FundKind = 'Opening' | 'Contribution' | 'Interest' | 'Withdrawal' | 'PaidOut' | 'Correction';
export type FundOverview = {
  accounts: { id: string; employeeNo: string; name: string; department: string; hasLeft: boolean; own: number; employer: number }[];
  interests: { id: string; from: string; until: string; percent: number; total: number; people: number; byName: string }[];
};
export type FundAccount = {
  id: string; fullName: string; employeeNo: string; department: string; fundNo: string | null; isMember: boolean; own: number; employer: number;
  entries: { id: string; on: string; kind: FundKind; own: number; employer: number; balance: number; note: string | null; byName: string; canRemove: boolean }[];
};
export type ExtraState = 'Draft' | 'Submitted' | 'Approved' | 'Paid';
export type ExtraRow = { id: string; name: string; month: string; component: string; state: ExtraState; people: number; total: number; requestId: string | null; paidOn: string | null; request: 'Pending' | 'Returned' | 'Approved' | 'Rejected' | 'Withdrawn' | null };
export type ExtraPayment = Omit<ExtraRow, 'people'> & {
  componentId: string; lines: { employmentId: string; employeeNo: string; name: string; department: string; method: PayMethod; accountNo: string | null; amount: number }[];
};
export type ExtraPayload = { name: string; month: string; component: string; componentBn: string | null; people: number; total: number; currency: string; parts: { department: string; people: number; amount: number }[] };
export type PayMethod = 'Bank' | 'MobileWallet' | 'Cash';
export type PaidPersonRow = {
  id: string; employeeNo: string; fullName: string; position: string; department: string; grade: string; gross: number | null; from: string | null; method: PayMethod | null;
};
export type PayProfile = {
  method: PayMethod; bankName: string | null; branch: string | null; routingNo: string | null; accountNo: string | null; taxNo: string | null; taxCategory: TaxCategory;
  hasDisabledChild: boolean; investment: number; inFund: boolean; getsOvertime: boolean; earlierYear: number | null; earlierIncome: number; earlierTax: number;
  accountName: string | null; swiftCode: string | null; fundNo: string | null; fundSince: string | null; insuranceNo: string | null; second: SecondAccount | null;
};
export type SalaryRow = {
  id: string; from: string; structureId: string; structure: string; gross: number; parts: { componentId: string; name: string; amount: number; isExtra: boolean }[];
};
export type PersonPay = { id: string; employeeNo: string; fullName: string; grade: string; hireDate: string; salaries: SalaryRow[]; profile: PayProfile | null; canEdit: boolean };
export type SalaryWish = { employmentId: string; structureId: string; gross: number; from: string; extras: { componentId: string; amount: number }[] | null };
export type SalaryChange = {
  employmentId: string; employeeNo: string; name: string; position: string; grade: string; from: string; structureId: string; structure: string; gross: number;
  parts: { componentId: string; name: string; nameBn: string | null; amount: number; isExtra: boolean }[]; oldGross: number | null; oldFrom: string | null;
  lowest: number | null; highest: number | null;
};
export type LineProblem = { line: number; text: string; code: 'format' | 'employee' | 'structure' | 'repeated' | 'own' | 'component' | 'noSalary' | 'twice' };
export type PayInput = {
  id: string; employmentId: string; name: string | null; component: string; kind: ComponentKind; amount: number; note: string | null; origin: 'Entered' | 'Imported' | 'Bonus' | 'Extra'; byName: string;
};
export type RunState = 'Draft' | 'Submitted' | 'Approved' | 'Paid' | 'Reversed';
export type RunTotals = { people: number; gross: number; deductions: number; net: number; employerCost: number; warnings: number; errors: number };
export type RunRow = { id: string; month: string; state: RunState; totals: RunTotals; paidOn: string | null };
export type IssueCode =
  | 'NetNegative' | 'NoAccount' | 'AccountChanged' | 'SharedAccount' | 'BigChange' | 'MostlyDeducted' | 'NoTimesheet' | 'LeaverOwes' | 'NoTaxTable';
export type PayIssue = { code: IssueCode; detail: string | null; isError: boolean };
export type Run = RunRow & {
  leftOut: { employmentId: string; employeeNo: string; name: string }[]; hasAttendance: boolean; calculatedAt: string; requestId: string | null; reversalId: string | null;
  before: { month: string; totals: RunTotals } | null; components: { name: string; kind: ComponentKind; amount: number; before: number | null }[];
  issues: { code: IssueCode; isError: boolean; count: number }[]; isOpen: boolean;
};
export type RunResult = {
  id: string; employmentId: string; employeeNo: string; name: string; department: string; gross: number; deductions: number; net: number; netBefore: number | null; issues: PayIssue[];
};
export type JournalLine = { account: string | null; text: string; department: string | null; debit: number | null; credit: number | null };
export type RunPayload = {
  month: string; people: number; gross: number; deductions: number; net: number; employerCost: number; currency: string; peopleBefore: number | null; netBefore: number | null;
  components: { name: string; nameBn: string | null; kind: ComponentKind; amount: number; before: number | null }[]; issues: Partial<Record<IssueCode, number>>; leftOut: number;
};
export type PayslipRow = { id: string; month: string; gross: number; deductions: number; net: number; paidOn: string };
export type Payslip = {
  id: string; month: string; state: RunState; paidOn: string | null; company: string; currency: string; employmentId: string; gross: number; deductions: number; net: number; employerCost: number;
  person: { employeeNo: string; name: string; position: string; department: string; grade: string; method: PayMethod; bankName: string | null; accountNo: string | null; taxNo: string | null; second: SecondAccount | null };
  figures: {
    basic: number; gross: number; paidDays: number; monthDays: number; taxable: number; tax: number;
    taxWork: { year: number; income: number; exempt: number; free: number; beforeRebate: number; rebate: number; yearTax: number; withheld: number; monthsLeft: number } | null;
  };
  issues: PayIssue[];
  lines: { name: string; kind: ComponentKind; source: string; amount: number; quantity: number | null; forMonth: string | null; note: string | null }[];
};
export type SettlementKind = 'Service' | 'Gratuity' | 'LeaveDays' | 'NoticePaid' | 'Expense' | 'Other' | 'NoticeMissing' | 'OtherCut' | 'Tax' | 'Loan';
export type SettlementState = 'Draft' | 'Submitted' | 'Approved' | 'Paid';
export type SettlementSheet = {
  employeeNo: string; name: string; position: string; department: string; hireDate: string; lastDay: string; reasonCode: string | null; years: number; months: number; countedYears: number;
  basic: number; gross: number; noticeOn: string | null; noticeNeeded: number | null; noticeGiven: number | null;
  lines: { kind: SettlementKind; amount: number; name: string | null; nameBn: string | null; days: number | null; rate: number | null; isChanged: boolean }[];
  issues: ('NoSalary' | 'SalaryOpen' | 'NoNotice' | 'NoRule' | 'OwesMore' | 'LoanLeft' | 'HasOpenPoints')[]; fund: number; loansLeft: number; method: PayMethod; bankName: string | null; accountNo: string | null; currency: string;
};
export type SettlementEntry = {
  serviceDays: number | null; noticeDays: number | null; leave: { leaveTypeId: string; days: number }[] | null; others: { name: string; amount: number }[] | null; tax: number; note: string | null;
};
export type Settlement = {
  id: string; state: SettlementState | null; isOpen: boolean; requestId: string | null; paidOn: string | null; entry: SettlementEntry; sheet: SettlementSheet; net: number; points: OpenPoint[];
  leave: { leaveTypeId: string; name: string; days: number; isPaidOut: boolean }[]; reason: string | null; company: string;
};
export type SettlementRow = {
  id: string; employeeNo: string; fullName: string; lastDay: string; reason: string | null; due: string; state: SettlementState | null; net: number | null; paidOn: string | null;
};
export type LeavingRule = { reasonCode: string; steps: { fromYears: number; daysPerYear: number }[]; notice: 'Nobody' | 'Employee' | 'Company'; noticeDays: number; countsGratuity: boolean };
export type SettlementRules = {
  leaving: LeavingRule[]; hasGratuity: boolean; gratuityFromYears: number; gratuityDays: number; gratuityLongYears: number; gratuityLongDays: number; roundsUpAfterMonths: number;
  payBase: 'Basic' | 'Gross'; dueInDays: number;
};
export type BenefitRules = {
  name: string; nameBn: string | null; kind: 'Health' | 'Life' | 'Accident' | 'Meal' | 'Transport' | 'Phone' | 'Childcare' | 'Pension' | 'Other'; provider: string | null; policyNo: string | null; from: string | null; until: string | null;
  about: string | null; aboutBn: string | null; cover: number | null; employeeShare: number; employerShare: number; perRelative: number; maxRelatives: number; minServiceMonths: number; minRank: number; needsYes: boolean; isActive: boolean;
};
export type BenefitPlan = { id: string; code: string; rules: BenefitRules; members: number; asked: number; employees: number; company: number };
export type BenefitMember = {
  id: string; planId: string; plan: string; employmentId: string; employee: string; from: string; until: string | null; state: 'Asked' | 'Active' | 'Declined' | 'Ended'; relatives: { name: string; relation: string; bornOn: string | null }[];
  memberNo: string | null; note: string | null; employeeShare: number; employerShare: number;
};
export type MyBenefits = {
  family: { name: string; relation: string }[]; members: BenefitMember[];
  plans: { id: string; code: string; rules: BenefitRules; hindrance: 'grade' | 'service' | null; isTaken: boolean }[];
};
export type LoanRules = {
  name: string; nameBn: string | null; maxTimesGross: number; maxAmount: number | null; maxInstallments: number; minServiceMonths: number; interestPercent: number;
  oneAtATime: boolean; isActive: boolean; interestBack?: boolean;
};
export type LoanProduct = { id: string; code: string; name: string; rules: LoanRules };
export type LoanStatus = RequestStatus | 'Cancelled' | 'Running' | 'Closed';
export type LoanRow = {
  id: string; employmentId: string; employee: string | null; productId: string; product: string; amount: number; interest: number; installments: number; installment: number;
  firstMonth: string; balance: number; requestId: string; status: LoanStatus;
};
export type LoanDetail = {
  loan: LoanRow; reason: string; guarantor: string | null; plan: { month: string; amount: number; balance: number }[];
  entries: { id: string; kind: 'PaidOut' | 'Interest' | 'FromSalary' | 'Repaid' | 'SalaryReversed'; amount: number; on: string; byName: string; note: string | null }[];
};
export type LoanPayload = {
  productId: string; product: string; productBn: string | null; amount: number; interest: number; installments: number; installment: number; firstMonth: string; reason: string;
  otherLoans: number; guarantor?: string | null; guarantorId?: string | null;
};
export type ExpenseTypeRules = { name: string; nameBn: string | null; maxAmount: number | null; receiptAbove: number | null; account: string | null; isActive: boolean; perKilometre: number | null };
export type CardCharge = { id: string; employmentId: string; employee: string | null; on: string; seller: string; amount: number; reference: string; claimId: string | null; claim: string | null };
export type RateRules = { name: string; nameBn: string | null; levels: { fromRank: number; perDay: number }[]; isActive: boolean };
export type ExpenseSettings = { maxAgeDays: number; allowanceAccount: string | null; advanceAccount: string | null; payableAccount: string | null; cardAccount: string | null };
export type ExpenseSetup = {
  settings: ExpenseSettings; canReadReceipts: boolean; types: { id: string; code: string; name: string; rules: ExpenseTypeRules }[];
  rates: { id: string; code: string; name: string; rules: RateRules }[];
};
export type TripLeg = { date: string; from: string; to: string; by: string };
export type TripRow = {
  id: string; employmentId: string; employee: string | null; purpose: string; destination: string; from: string; to: string; days: number; legs: TripLeg[]; rateId: string | null;
  perDay: number; estimate: number; advance: number; advancePaidOn: string | null; requestId: string; status: RequestStatus | 'Cancelled'; isClaimed: boolean; more?: Record<string, unknown> | null;
};
export type TripPayload = {
  purpose: string; destination: string; from: string; to: string; days: number; legs: TripLeg[]; perDay: number; estimate: number; advance: number; currency: string; more?: Record<string, unknown> | null;
};
export type ClaimLine = {
  date: string; typeId: string; amount: number | null; note: string | null; receiptId: string | null; currency: string | null; foreign: number | null; rate: number | null; more?: Record<string, unknown> | null; chargeId?: string | null; isPrivate?: boolean;
};
export type ClaimRow = {
  id: string; employmentId: string; employee: string | null; title: string; tripId: string | null; lines: ClaimLine[]; allowanceDays: number; allowance: number; advance: number; onCard: number;
  total: number; payable: number; requestId: string; paidOn: string | null; paidMonth: string | null; status: RequestStatus | 'Cancelled';
};
export type ClaimPayload = {
  title: string; trip: string | null; allowanceDays: number; allowance: number; advance: number; onCard?: number; total: number; payable: number; currency: string;
  lines: {
    date: string; type: string; typeBn: string | null; amount: number; note: string | null; receiptId: string | null; currency: string | null; foreign: number | null; rate: number | null; more?: Record<string, unknown> | null; isOnCard?: boolean; isPrivate?: boolean;
  }[];
  findings: { line: number; code: 'OverLimit' | 'NoReceipt' | 'Old' | 'OutsideTrip' | 'ReceiptUsed'; detail: string | null }[];
};

export type Criterion = { text: string; required: boolean };
export type RequisitionPayload = {
  number: string; position: string; department: string; grade: string; seats: number; vacant: number; hiringManager: string | null;
  neededBy: string; reason: string; description: string; criteria: Criterion[]; more?: Record<string, unknown> | null;
};
export type OfferPayload = {
  applicationId: string; number: string; position: string; department: string; grade: string; salary: number; currency: string; startDate: string; manager: string | null; more?: Record<string, unknown> | null;
};
export type RequisitionRow = {
  id: string; number: string; seats: number; hired: number; neededBy: string; state: 'Submitted' | 'Open' | 'Closed'; requestId: string;
  position: string; department: string; approval: RequestStatus; candidates: number; isPublished: boolean; publishedUntil: string | null;
};
export type Stage = 'Applied' | 'Screening' | 'Interview' | 'Offer' | 'Hired' | 'Rejected' | 'Withdrawn';
export type Requisition = Omit<RequisitionRow, 'candidates'> & {
  more?: Record<string, unknown> | null; reason: string; description: string; criteria: Criterion[]; positionId: string; hiringManagerId: string | null; hiringManager: string | null; grade: string; place: string | null;
  applications: { id: string; fullName: string; channel: Channel; source: string | null; stage: Stage; met: number; isChecked: boolean }[];
};
export type Check = { result: 'Met' | 'NotMet' | 'Unknown'; evidence: string | null };
export type Recommendation = 'Yes' | 'Unsure' | 'No';
export type Channel = 'CareerPage' | 'Referral' | 'JobBoard' | 'Agency' | 'SocialMedia' | 'WalkIn' | 'TalentPool' | 'Other';
export type EndCause = 'MissingRequirement' | 'TestResult' | 'InterviewResult' | 'CheckResult' | 'BetterCandidate' | 'Salary' | 'JobClosed' | 'NoAnswer' | 'CandidateWithdrew' | 'Other';
export type InterviewRow = {
  id: string; round: string; at: string; minutes: number; place: string | null; isCancelled: boolean; interviewer: string; isDone: boolean;
  recommendation: Recommendation | null; comment: string | null; ratings: (number | null)[];
};
export type TestRow = {
  id: string; title: string; instructions: string | null; dueOn: string | null; maxScore: number; passScore: number; scoredByName: string | null; isDone: boolean;
  score: number | null; isPassed: boolean | null; comment: string | null;
};
export type InquiryKind = 'Reference' | 'Employment' | 'Education' | 'Background';
export type InquiryRow = {
  id: string; kind: InquiryKind; state: 'Open' | 'Clear' | 'Concern'; consentAt: string; doneAt: string | null; doneByName: string | null; contact: string | null; notes: string | null;
};
export type Summary = { for: string[]; against: string[]; open: string[] };
export type Questions = { questions: { criterion: string; question: string; goodAnswer: string }[] };
export type Letter = {
  text: string; company: string; candidate: string; number: string; position: string; department: string; grade: string; manager: string | null;
  salary: number; currency: string; startDate: string; answerBy: string | null; today: string; more?: Record<string, unknown> | null;
};
export type HiringSettings = { isCareerPageOn: boolean; intro: string | null; introBn: string | null; letter: string; letterBn: string; company: string };
export type HiringReport = {
  from: string; to: string; funnel: { stage: Stage; count: number }[]; channels: { channel: Channel; applied: number; hired: number }[]; causes: { cause: EndCause; count: number }[];
  waits: { stage: Stage; days: number; count: number }[]; offers: { accepted: number; declined: number; waiting: number }; daysToHire: number | null; daysToFill: number | null; openRequisitions: number; openSeats: number; lateRequisitions: number;
};
export type OpenJob = {
  id: string; number: string; position: string; department: string; place: string | null; seats: number; until: string; description: string; criteria: Criterion[]; since: string; more?: Record<string, unknown> | null;
};
export type CareerPage = { company: string; intro: string | null; currency: string; jobs: OpenJob[] };
export type CandidateStep = 'Received' | 'InReview' | 'Interview' | 'Offer' | 'Hired' | 'Ended';
export type CandidateStatus = {
  number: string; position: string; isActive: boolean; step: CandidateStep; appliedAt: string; keepUntil: string;
  choice: { minutes: number; place: string | null; times: string[] } | null;
  interviews: { at: string; minutes: number; place: string | null }[]; tests: { title: string; instructions: string | null; dueOn: string | null }[];
};
export type Referral = { id: string; fullName: string; position: string; step: CandidateStep };
export type TaskOwner = 'Hr' | 'Manager' | 'Employee';
export type TaskRow = {
  id: string; employmentId: string; fullName: string; kind: 'Onboarding' | 'Offboarding' | 'Other'; title: string; owner: TaskOwner; dueOn: string;
  doneAt: string | null; doneByName: string | null; canMark: boolean;
};
export type TaskTemplate = { id: string; kind: 'Onboarding' | 'Offboarding'; title: string; titleBn: string | null; owner: TaskOwner; days: number; isActive: boolean };
export type Application = {
  id: string; candidateId: string; fullName: string; channel: Channel; source: string | null; referredBy: string | null; message: string | null; stage: Stage; isActive: boolean; checkedByName: string | null; checks: Check[];
  criteria: Criterion[]; cv: string | null; email: string | null; phone: string | null; consentAt: string; keepUntil: string; isErased: boolean;
  choice: { times: string[]; minutes: number; place: string | null; round: string } | null; pool: { since: string; note: string | null } | null;
  requisition: { id: string; number: string; state: RequisitionRow['state']; position: string; department: string; hiringManagerId: string | null };
  moves: { to: Stage; cause: EndCause | null; reason: string | null; byName: string; at: string }[];
  interviews: InterviewRow[]; hidesResults: boolean; tests: TestRow[]; inquiries: InquiryRow[];
  offer: {
    salary: number; currency: string; startDate: string; answerBy: string | null; managerId: string | null; manager: string | null; more?: Record<string, unknown> | null;
    state: 'Submitted' | 'Approved' | 'Accepted' | 'Declined' | 'Cancelled'; requestId: string; approval: RequestStatus;
  } | null;
};
export type PoolPerson = {
  id: string; fullName: string; email: string | null; phone: string | null; poolNote: string | null; inPoolSince: string; keepUntil: string;
  applications: { id: string; stage: Stage; position: string; met: number; criteria: number }[];
};
export type MyInterview = {
  id: string; round: string; at: string; minutes: number; place: string | null; ratings: (number | null)[]; scoredAt: string | null; recommendation: Recommendation | null; comment: string | null; candidate: string; applicationId: string;
  criteria: Criterion[]; position: string; cv: string | null;
};
export type StepCondition = { fact: string; comparison: 'AtLeast' | 'Below' | 'Is' | 'IsNot'; value: string };
export type StepRule = {
  kind: 'CurrentManager' | 'NewManager' | 'Role' | 'DepartmentHead' | 'Position' | 'Person'; role: Role | null; targetId: string | null; withPrevious: boolean;
  condition: StepCondition | null; remindAfterDays: number | null; escalateAfterDays: number | null; escalateTo: Role | null;
};
export type TriedStep = { step: number | null; result: 'Decides' | 'PassedOver' | 'NotNeeded'; role: Role | null; name: string | null; holders: string[]; isHrInstead: boolean };
export type Definition = { id: string; transactionType: TransactionType; version: number; isActive: boolean; steps: StepRule[];
  facts: { name: string; isNumber: boolean }[]; targetNames: Record<string, string | null>;
};

export type ScaleStep = { value: number; name: string; nameBn: string | null };
export type PerformanceSettings = { ratings: ScaleStep[]; levels: ScaleStep[]; minAnswers: number; maxGoals: number };
export type KpiRules = { name: string; nameBn: string | null; unit: string; lowerIsBetter: boolean; about: string | null; isActive: boolean };
export type CompetencyRules = { name: string; nameBn: string | null; group: string; groupBn: string | null; about: string | null; aboutBn: string | null; inReviews: boolean; isActive: boolean };
export type Kpi = { id: string; code: string; name: string; rules: KpiRules };
export type Competency = { id: string; code: string; name: string; group: string; about: string | null; rules: CompetencyRules };
export type PerformanceSetup = { settings: PerformanceSettings; canDraft: boolean; kpis: Kpi[]; competencies: Competency[] };
export type CycleState = 'Goals' | 'Reviews' | 'Calibration' | 'Submitted' | 'Closed';
export type CycleBody = { name: string; from: string; to: string; selfDue: string; managerDue: string; goalWeight: number };
export type Cycle = CycleBody & { id: string; state: CycleState; requestId: string | null; requestStatus: RequestStatus | null };
export type GoalData = {
  id: string; title: string; measure: string | null; kpiId: string | null; parentId: string | null; unit: string; lowerIsBetter: boolean; start: number; target: number; weight: number; due: string;
  category: GoalCategory | null; priority: GoalPriority; startOn: string | null; steps: GoalStep[] | null;
};
export type GoalCategory = 'Business' | 'Quality' | 'People' | 'Development' | 'Other';
export type GoalPriority = 'Normal' | 'High' | 'Low';
export type GoalHealth = 'OnTrack' | 'AtRisk' | 'Behind';
export type GoalStep = { id: string; text: string; due: string };
export type TeamGoals = {
  team: Named[]; withoutParent: number;
  goals: { key: string; title: string; unit: string; due: string; isCompany: boolean; progress: number; servedBy: { id: string; employmentId: string; name: string; title: string; progress: number; health: GoalHealth | null; due: string }[] }[];
};
export type Goal = { id: string; key: string; data: GoalData; actual: number; progress: number; updatedOn: string | null; health?: GoalHealth | null; doneSteps?: string[] };
export type CompanyGoal = Goal & { servedBy: number };
type Person = { id: string; fullName: string; employeeNo: string; position: string; department: string };
export type GoalSheet = {
  employee: Person; isSelf: boolean; planState: 'Draft' | 'Submitted' | 'Agreed'; requestId: string | null; requestStatus: RequestStatus | null; draft: GoalData[]; canPlan: boolean; canReport: boolean;
  goals: (Goal & { serves: string | null; updates: { on: string; value: number; note: string | null; byName: string }[] })[]; above: { key: string; title: string; isCompany: boolean }[];
};
export type GoalsPayload = {
  cycleId: string; employmentId: string; cycle: string; isChange: boolean;
  goals: (Omit<GoalData, 'id' | 'kpiId' | 'parentId'> & { serves: string | null; oldTarget: number | null; oldWeight: number | null; isNew: boolean })[];
};
export type ResultsPayload = {
  cycle: string; people: number; withoutReview: number; changed: number; ratings: (ScaleStep & { people: number })[]; departments: { department: string; people: number; average: number }[];
};
export type ReviewState = 'Open' | 'Written' | 'Shared' | 'Read';
export type PerformancePeople = {
  total: number; pageSize: number; state: CycleState;
  items: (Person & {
    plan: GoalSheet['planState'] | null; goals: number; progress: number | null; reviewId: string | null; review: ReviewState | null; selfAt: string | null; managerAt: string | null; reviewer: string | null;
    score: number | null; final: number | null; finalNote: string | null;
  })[];
};
export type MyPerformance = {
  reviews: { id: string; cycleId: string; state: ReviewState; selfAt: string | null; final: number | null }[];
  feedback: { id: string; state: 'Asked' | 'Given' | 'Declined'; employee: string; cycle: string; due: string; canGive: boolean }[];
};
export type Mark = { of: string; value: number; note: string | null };
export type ReviewText = { goals: Mark[]; competencies: Mark[]; strengths: string | null; improve: string | null; comment: string | null };
export type ReviewDetail = {
  id: string; employmentId: string; employee: string; reviewerId: string | null; reviewer: string | null; cycle: { id: string; name: string; state: CycleState; selfDue: string; managerDue: string; goalWeight: number };
  state: ReviewState; isSelf: boolean; isReviewer: boolean; canWriteSelf: boolean; canWriteManager: boolean; canAsk: boolean; canAnswer: boolean; canManage: boolean; canSetFinal: boolean;
  goals: { key: string; data: GoalData; actual: number; progress: number }[]; competencies: { id: string; name: string; about: string | null }[];
  self: ReviewText | null; selfAt: string | null; manager: ReviewText | null; managerAt: string | null; score: number | null; final: number | null; finalNote: string | null; answer: string | null; readAt: string | null;
  givers: { id: string; name: string; relation: 'Colleague' | 'Report'; state: 'Proposed' | 'Asked' | 'Given' | 'Declined'; text: ReviewText | null }[];
  colleagues: { count: number; marks: { of: string; average: number }[]; strengths: string[]; improve: string[] } | null; feedbackCount: number; minAnswers: number;
};
export type PlanStep = { what: string; measure: string; due: string; doneOn: string | null };
export type ImprovementPlan = {
  id: string; employmentId: string; employee: string; reason: string; support: string | null; from: string; to: string; steps: PlanStep[]; talks: { on: string; text: string; byName: string }[];
  outcome: string | null; requestId: string; isMine: boolean; status: RequestStatus | 'Running' | 'Reached' | 'NotReached' | 'Cancelled';
};
export type PersonPerformance = {
  isSelf: boolean; isEmployed: boolean;
  cycles: {
    id: string; name: string; from: string; to: string; state: CycleState; plan: GoalSheet['planState'] | null; progress: number | null;
    goals: { id: string; title: string; weight: number; due: string; progress: number; health: GoalHealth | null }[];
    reviewId: string | null; review: ReviewState | null; selfAt: string | null; managerAt: string | null; reviewer: string | null; score: number | null; final: number | null; finalNote: string | null;
  }[];
  improvement: { id: string; reason: string; from: string; to: string; steps: number; done: number; status: ImprovementPlan['status'] }[];
};
export type LearningWay = 'Training' | 'OnTheJob' | 'Mentor' | 'Reading' | 'Other';
export type DevelopmentStep = { id: string; competencyId: string | null; skill: string | null; what: string; way: LearningWay; due: string; note: string | null; doneOn: string | null };
export type SkillProfile = {
  employee: Person; isSelf: boolean; steps: DevelopmentStep[];
  skills: { id: string; name: string; group: string; about: string | null; need: number | null; level: number | null; seenBy: string | null; seenOn: string | null; note: string | null; own: number | null; trainings: { courseId: string; title: string; minutes: number }[] }[];
  next: { id: string; title: string; department: string; grade: string; missing: { skill: string; need: number; level: number | null }[] }[];
};
export type SkillMatrix = {
  skills: { id: string; name: string; group: string; below: number }[]; isCut: boolean;
  people: { id: string; employeeNo: string; fullName: string; position: string; need: Record<string, number>; has: Record<string, number> }[];
};
export type SkillNeed = { competencyId: string; departmentId: string | null; gradeId: string | null; level: number };
export type CareerStep = { id: string; fromId: string; from: string; toId: string; to: string };
export type Readiness = 'Now' | 'InAYear' | 'Later';
export type Succession = {
  positionId: string; position: string; department: string; risk: 'Low' | 'Medium' | 'High'; holders: string[];
  successors: { employmentId: string; name: string; readiness: Readiness; note: string | null; hasLeft: boolean }[];
};

export type Named = { id: string; name: string };
export type GradeStep = { from: number; name: string; nameBn: string | null };
export type TrainingSettings = {
  heading: string; headingBn: string | null; signer: string; signerTitle: string; secondSigner: string | null; secondSignerTitle: string | null; publicAddress: string | null;
  remindDays: number; renewDays: number; grades: GradeStep[];
};
export type TrainingSetup = {
  settings: TrainingSettings; canDraft: boolean; units: (Named & { parentId: string | null })[]; positions: Named[]; grades: Named[]; locations: Named[]; skills: Named[];
  courses: { id: string; code: string; title: string; isRetired: boolean }[]; banks: (Named & { about: string | null; questions: number })[];
};
export type CourseData = {
  title: string; titleBn: string | null; category: string; categoryBn: string | null; about: string | null; aboutBn: string | null; isMandatory: boolean; isOpen: boolean; minutes: number; ownerId: string | null;
  needs: string[]; skills: string[]; givesCertificate: boolean; mustRelease: boolean; validMonths: number | null; isRetired: boolean;
  provider: string | null; level: string | null; language: string | null; credits: number | null; cost: number | null;
};
export type CourseRow = {
  id: string; code: string; title: string; category: string; isMandatory: boolean; isOpen: boolean; minutes: number; isRetired: boolean; version: number | null; hasDraft: boolean; open: number; done: number;
};
export type VersionState = 'Draft' | 'Submitted' | 'Published';
export type CourseDetail = {
  id: string; code: string; data: CourseData; title: string; owner: string | null;
  versions: { id: string; number: number; state: VersionState; effectiveFrom: string; mustRepeat: boolean; note: string | null; publishedAt: string | null; isInForce: boolean; requestId: string | null; requestStatus: RequestStatus | null; items: number }[];
  exams: { id: string; code: string; title: string; isRequired: boolean; isRetired: boolean }[];
};
export type ContentItem = { id: string; title: string; kind: 'File' | 'Link' | 'Text' | 'Question' | 'Package'; fileId: string | null; url: string | null; text: string | null; seconds: number; isRequired: boolean; options?: string[] | null; right?: number[] | null; why?: string | null };
export type PackagePlay = { title: string; units: { id: string; title: string; isDone: boolean; score: number | null; ticket: string; url: string }[] };
export type ContentSection = { id: string; title: string; items: ContentItem[] };
export type TrainingFile = { id: string; name: string; contentType: string; length: number };
export type ContentVersion = {
  id: string; courseId: string; course: string; number: number; sections: ContentSection[]; effectiveFrom: string; mustRepeat: boolean; note: string | null; state: VersionState; requestId: string | null;
  requestStatus: RequestStatus | null; publishedAt: string | null; canEdit: boolean; files: TrainingFile[];
};
export type FilePreview = { canShow: boolean; pages: string[]; sheets: { name: string; rows: string[][]; isCut: boolean }[] };
export type LearningPath = { id: string; data: { title: string; titleBn: string | null; about: string | null; courseIds: string[]; inOrder: boolean; isRetired: boolean } };
export type AudienceRule = {
  everyone: boolean; unitIds: string[]; positionIds: string[]; gradeIds: string[]; locationIds: string[]; employmentIds: string[]; hiredFrom: string | null; hiredTo: string | null;
};
export type TrainingRule = {
  id: string; courseId: string | null; title: string; isPath: boolean; dueOn: string | null; dueDays: number | null; from: string; byName: string; isEnded: boolean; everyone: boolean;
  hiredFrom: string | null; hiredTo: string | null; who: string[]; morePeople: number; open: number; done: number;
};
export type CertificateState = 'Waiting' | 'Valid' | 'Revoked' | 'Expired';
export type MyTraining = {
  id: string; courseId: string; title: string; category: string; isMandatory: boolean; minutes: number; cause: 'Assigned' | 'Chosen' | 'NewVersion' | 'Renewal'; state: 'Open' | 'Done'; due: string | null; isLate: boolean;
  isStarted: boolean; isLearnt: boolean; percent: number; doneOn: string | null; validUntil: string | null; stars: number | null; after: string[]; certificateId: string | null; certificate: CertificateState | null;
};
export type CatalogueCourse = {
  id: string; title: string; category: string; about: string | null; minutes: number; givesCertificate: boolean; skills: string[]; helps: string[]; state: 'Open' | 'Done' | null; enrolmentId: string | null;
};
export type LearnItem = Omit<ContentItem, 'text'> & { text: string | null; spent: number; place: number; isDone: boolean; answersWanted: number | null };
export type Learn = {
  id: string; title: string; about: string | null; minutes: number; due: string | null; state: 'Open' | 'Done'; isLearnt: boolean; doneOn: string | null; validUntil: string | null; stars: number | null; opinion: string | null;
  number: number; note: string | null; after: string[]; needsExam: boolean; certificateId: string | null; sections: { id: string; title: string; items: LearnItem[] }[]; files: TrainingFile[]; lastItem: string | null;
};
export type TrainingPeople = {
  total: number; pageSize: number; courses: { id: string; title: string }[]; units: Named[];
  items: {
    id: string; employmentId: string; employeeNo: string; fullName: string; department: string; course: string; state: 'Open' | 'Done'; due: string | null; doneOn: string | null; validUntil: string | null; isLate: boolean; percent: number;
    isLearnt: boolean; effect: number | null; effectNote: string | null; canJudge: boolean;
  }[];
};
export type EmployeeTraining = {
  id: string; title: string; state: 'Open' | 'Done'; due: string | null; doneOn: string | null; validUntil: string | null; isLate: boolean; certificateId: string | null; certificate: CertificateState | null; percent: number | null;
};
export type TrainingReport = {
  people: number; open: number; late: number; done: number; hours: number; attempts: number; passPercent: number | null; certificates: number;
  courses: { id: string; title: string; given: number; done: number; late: number; hours: number; attempts: number; passPercent: number | null; stars: number | null; effect: number | null }[];
  departments: { department: string; given: number; done: number; late: number }[];
};
export type CertificateList = {
  total: number; pageSize: number; waiting: number;
  items: { id: string; number: string; holder: string; title: string; percent: number | null; issuedOn: string; validUntil: string | null; state: CertificateState; reason: string | null; isMine: boolean }[];
};
export type CertificatePaper = Omit<TrainingSettings, 'remindDays' | 'renewDays' | 'grades'> & {
  id: string; number: string; holder: string; title: string; titleBn: string | null; percent: number | null; grade: string | null; issuedOn: string; validUntil: string | null; state: CertificateState; reason: string | null;
  company: string; companyCode: string;
};
export type CertificateCheck = { number: string; company: string; holder: string; title: string; issuedOn: string; validUntil: string | null; state: CertificateState };

export type QuestionType =
  | 'SingleChoice' | 'Checkboxes' | 'Dropdown' | 'TrueFalse' | 'ShortAnswer' | 'Paragraph' | 'ChoiceGrid' | 'CheckboxGrid' | 'Matching' | 'FillBlanks' | 'Rating' | 'FileUpload';
export type Difficulty = 'Easy' | 'Medium' | 'Hard';
export type QuestionData = {
  type: QuestionType; text: string; options: string[]; rows: string[]; right: number[][]; words: string[][]; marks: number; partMarks: boolean; explanation: string | null; guide: string | null;
  difficulty: Difficulty; tags: string[]; isRetired: boolean;
};
export type Question = { id: string; bankId: string; data: QuestionData };
export type ExamRules = {
  minutes: number; passPercent: number; attempts: number; wrongPercent: number; shuffleQuestions: boolean; shuffleOptions: boolean; showRight: 'Never' | 'AfterPassing' | 'Always'; waitHours: number; learnAgain: boolean;
  instructions: string | null;
};
export type ExamSection = { id: string; title: string; about: string | null; questionIds: string[]; take: number | null };
export type ExamData = { title: string; titleBn: string | null; courseId: string | null; isRequired: boolean; isRetired: boolean };
export type ExamRow = {
  id: string; code: string; title: string; course: string | null; isRequired: boolean; isRetired: boolean; version: number | null; hasDraft: boolean; attempts: number; passed: number; toMark: number;
};
export type ExamDetail = {
  id: string; code: string; data: ExamData; title: string; course: string | null;
  versions: { id: string; number: number; state: VersionState; rules: ExamRules; questions: number; publishedAt: string | null; requestId: string | null; requestStatus: RequestStatus | null }[];
  schedules: { id: string; from: string; to: string | null; audience: AudienceRule | null; byName: string; isCancelled: boolean }[];
};
export type ExamVersion = {
  id: string; examId: string; title: string; number: number; state: VersionState; requestId: string | null; requestStatus: RequestStatus | null; rules: ExamRules; sections: ExamSection[]; canEdit: boolean;
  questions: { id: string; data: QuestionData }[];
};
export type AttemptLine = {
  id: string; employee: string | null; number: number; state: 'Running' | 'Waiting' | 'Marked'; startedAt: string; handedInAt: string | null; score: number | null; percent: number | null; isPassed: boolean | null; timesAway: number | null;
};
export type ExamResults = { total: number; pageSize: number; items: AttemptLine[]; questions: { id: string; text: string; asked: number; percent: number }[] };
export type MyExam = {
  id: string; title: string; isRequired: boolean; from: string; to: string | null; minutes: number; passPercent: number; wrongPercent: number; instructions: string | null; questions: number; attemptsLeft: number;
  reason: 'Passed' | 'Closed' | 'Content' | 'Marking' | 'Used' | 'Early' | 'Wait' | null; waitUntil: string | null; enrolmentId: string | null; runningId: string | null; attempts: AttemptLine[];
};
export type Answer = { of: string; picks?: number[][] | null; texts?: string[] | null; fileId?: string | null };
export type PaperQuestion = { id: string; type: QuestionType; text: string; options: string[]; rows: string[]; marks: number };
export type Paper = {
  id: string; title: string; state: AttemptLine['state']; number: number; endsAt: string; now: string; instructions: string | null; wrongPercent: number;
  sections: { id: string; title: string; about: string | null; questions: PaperQuestion[] }[] | null; answers: Answer[] | null; files: Named[] | null;
};
export type ExamResult = {
  id: string; title: string; employee: string | null; isMine: boolean; state: AttemptLine['state']; number: number; startedAt: string; handedInAt: string | null; score: number | null; most: number; percent: number | null;
  isPassed: boolean | null; passPercent: number; markedByName: string | null; timesAway: number | null; canMark: boolean; canDraft: boolean; showsRight: boolean; files: Named[];
  questions: (PaperQuestion & {
    points: number | null; note: string | null; needsMark: boolean; picks: number[][] | null; texts: string[] | null; fileId: string | null; right: number[][] | null; words: string[][] | null; explanation: string | null; guide: string | null;
  })[];
};
export type MarkingRow = { id: string; exam: string; employee: string | null; handedInAt: string; open: number; isMine: boolean };

export type AskKind = 'Scale' | 'Recommend' | 'YesNo' | 'Choice' | 'Choices' | 'Text';
export type Theme = 'Work' | 'Manager' | 'Team' | 'Growth' | 'Pay' | 'Wellbeing' | 'Company' | 'Other';
export type SurveyKind = 'Pulse' | 'Engagement' | 'Satisfaction' | 'Feedback';
export type SurveyMoment = 'AfterJoining' | 'BeforeLeaving';
export type SurveyState = 'Draft' | 'Planned' | 'Open' | 'Closed';
export type AskItem = { id: string; kind: AskKind; text: string; textBn: string | null; theme: Theme; isRequired: boolean; options: { id: string; text: string; textBn: string | null }[] | null };
export type SurveyData = {
  title: string; titleBn: string | null; about: string | null; aboutBn: string | null; kind: SurveyKind; isAnonymous: boolean; questions: AskItem[]; audience: AudienceRule; from: string; to: string; repeatMonths: number | null;
  moment?: SurveyMoment | null; momentDays?: number;
};
export type SurveyDetail = { id: string; state: SurveyState; data: SurveyData; minimumGroup: number; openedOn: string | null; closedOn: string | null; isShared: boolean; byName: string };
export type SurveyRow = {
  id: string; title: string; kind: SurveyKind; state: SurveyState; isAnonymous: boolean; from: string; to: string; repeatMonths: number | null; moment: SurveyMoment | null; momentDays: number; invited: number; answered: number; isShared: boolean; byName: string;
};
export type MySurvey = { id: string; title: string; kind: SurveyKind; state: SurveyState; isAnonymous: boolean; to: string; isAnswered: boolean; isShared: boolean; questions: number };
export type SurveyForm = {
  id: string; title: string; about: string | null; isAnonymous: boolean; minimumGroup: number; to: string; isOpen: boolean; isAnswered: boolean;
  questions: { id: string; kind: AskKind; text: string; isRequired: boolean; options: { id: string; text: string }[] | null }[];
};
export type GroupLine = { name: string; answers: number; themes: Partial<Record<Theme, number>> };
export type SurveySummary = { themes: { name: string; about: string; idea: string | null }[] };
export type SurveyResults = {
  id: string; title: string; kind: SurveyKind; isAnonymous: boolean; minimumGroup: number; from: string; to: string; closedOn: string; isShared: boolean; isFull: boolean; invited: number; answered: number; percent: number; score: number | null;
  themes: { theme: Theme; average: number }[];
  questions: {
    id: string; kind: AskKind; theme: Theme; text: string; options: { id: string; text: string }[] | null; comments: string[];
    result: { answers: number; isHidden: boolean; average: number | null; favourable: number | null; promoters: number | null; counts: Record<string, number> | null };
  }[];
  units: GroupLine[] | null; tenures: GroupLine[] | null; participation: { name: string; invited: number; answered: number }[] | null;
  trend: { id: string; from: string; answers: number; score: number | null; themes: Partial<Record<Theme, number>> }[] | null; summary: SurveySummary | null;
};
type Coded = { code: string; name: string };
export type RecognitionPage = {
  total: number; pageSize: number; values: Coded[];
  items: { id: string; from: string; to: string[]; value: string | null; text: string; at: string; isPublic: boolean; applause: number; haveApplauded: boolean; canRemove: boolean; isFromMe: boolean; isForMe: boolean }[];
};
export type Coming = 'Yes' | 'No' | 'Waiting';
export type EventRow = { id: string; title: string; place: string; starts: string; ends: string; seats: number | null; isCancelled: boolean; coming: number; mine: Coming | null; isMeant: boolean };
export type EventData = {
  title: string; titleBn: string | null; about: string | null; aboutBn: string | null; place: string; link: string | null; starts: string; ends: string; seats: number | null; answerBy: string | null; audience: AudienceRule;
};
export type EventDetail = {
  id: string; title: string; about: string | null; place: string; link: string | null; starts: string; ends: string; seats: number | null; answerBy: string | null; isCancelled: boolean; cancelledWhy: string | null; isMeant: boolean; mine: Coming | null;
  hasBegun: boolean; canAnswer: boolean; canSayYes: boolean; coming: number; waiting: number; came: number; data: EventData | null; people: { employmentId: string; name: string; coming: Coming; hasCome: boolean | null }[] | null;
};
export type SuggestionState = 'New' | 'Reviewing' | 'Planned' | 'Done' | 'Declined';
export type SuggestionPage = {
  total: number; pageSize: number; anonymousSuggestions: boolean; subjects: Coded[]; canAnswer: boolean;
  items: {
    id: string; title: string; text: string; subject: string | null; on: string; state: SuggestionState; isPublished: boolean; answer: string | null; answeredBy: string | null; answeredOn: string | null; author: string | null; isMine: boolean;
    votes: number; haveVoted: boolean;
  }[];
};
export type ActionRow = {
  id: string; title: string; text: string | null; theme: Theme; source: 'None' | 'Survey' | 'Suggestion'; sourceId: string | null; sourceName: string | null; ownerId: string; owner: string; due: string; state: 'Open' | 'Done' | 'Dropped';
  percent: number; isPublic: boolean; isLate: boolean; canReport: boolean; canChange: boolean; notes: { on: string; by: string; percent: number; text: string }[];
};
export type CaseState = 'Received' | 'Investigating' | 'Resolved' | 'Closed' | 'Withdrawn';
export type Severity = 'Normal' | 'High' | 'Urgent';
export type CaseRow = {
  id: string; number: string; kind: string | null; severity: Severity; subject: string; state: CaseState; on: string; dueOn: string; isAnonymous: boolean; handlerName: string | null; isLate: boolean; raisedBy: string | null; isForMe: boolean;
};
export type CaseList = { mayHandle: boolean; caseDays: number; anonymousCases: boolean; kinds: Coded[]; mine: CaseRow[]; toHandle: CaseRow[] };
export type Finding = 'Upheld' | 'PartlyUpheld' | 'NotUpheld' | 'NotProven' | 'Settled';
export type CaseDetail = {
  id: string; number: string; kindCode: string; kind: string | null; severity: Severity; subject: string; text: string; state: CaseState; on: string; dueOn: string; isAnonymous: boolean; handlerUserId: string | null; handlerName: string | null;
  isLate: boolean; raisedBy: string | null; about: string[]; finding: Finding | null; outcome: string | null; resolvedOn: string | null; reopened: number; isRaiser: boolean; canReopen: boolean; reopenUntil: string | null;
  handlers: { userId: string; name: string }[]; kinds: Coded[];
  entries: { order: number; kind: 'Message' | 'Note' | 'Step' | 'Opened'; isFromRaiser: boolean; byName: string; at: string; hasHour: boolean; text: string; fileId: string | null; fileName: string | null }[];
};
export type EngagementOverview = {
  surveys: { id: string; title: string; from: string; percent: number; score: number | null; recommend: number | null }[]; openSurveys: number; recognitions: number; recognisedPercent: number;
  values: { name: string; count: number }[]; departments: { name: string; people: number; recognised: number }[]; newSuggestions: number; openSuggestions: number; openActions: number; lateActions: number;
};
export type Listed = { code: string; name: string; nameBn: string | null; isRetired: boolean };
export type EngagementSettings = {
  values: Listed[]; subjects: Listed[]; caseKinds: Listed[]; minimumGroup: number; thanksPerDay: number; anonymousSuggestions: boolean; anonymousCases: boolean; caseDays: number; reopenDays: number;
};

export type TicketState = 'New' | 'Working' | 'Waiting' | 'Solved' | 'Closed';
export type TicketPriority = 'Low' | 'Normal' | 'High' | 'Urgent';
export type Helpdesk = {
  categories: (Named & { about: string | null; isConfidential: boolean; answerHours: number; solveHours: number; canHelp: boolean })[];
  tickets: { id: string; number: string; subject: string; category: string; state: TicketState; at: string; helperName: string | null; rating: number | null; solveDue: string | null; isLate: boolean }[];
  hasQueue: boolean; canAsk: boolean; canSet: boolean; seesReport: boolean; hasAssistant: boolean;
};
export type QueueView = 'Open' | 'Mine' | 'Free' | 'Late' | 'Waiting' | 'Solved' | 'All';
export type TicketQueue = {
  total: number; pageSize: number; counts: { open: number; mine: number; free: number; late: number; waiting: number };
  items: { id: string; number: string; at: string; requester: string | null; subject: string; category: string; isConfidential: boolean; priority: TicketPriority; state: TicketState; helperName: string | null; answeredAt: string | null; answerDue: string; solveDue: string; isLate: boolean }[];
};
export type TicketDetail = {
  id: string; number: string; subject: string; state: TicketState; priority: TicketPriority; categoryId: string; category: string; isConfidential: boolean; at: string; sentByName: string | null; more: Record<string, unknown> & { followUpOn: string | null }; helperUserId: string | null; helperName: string | null;
  answerDue: string; answeredAt: string | null; solveDue: string; solvedAt: string | null; isAnswerLate: boolean; isSolveLate: boolean; reopened: number; rating: number | null; ratingNote: string | null; isRequester: boolean; requesterId: string; requester: string | null;
  closesOn: string | null; canDraft: boolean; seesEmployee: boolean; helpers: { userId: string; name: string }[]; categories: (Named & { staysMine: boolean })[];
  entries: { order: number; kind: 'Message' | 'Note' | 'Step'; isFromRequester: boolean; byName: string; at: string; text: string; fileId: string | null; fileName: string | null }[];
};
export type FoundHelp = { kind: string; title: string; text: string; link: string };
export type ArticleData = { categoryId: string | null; title: string; titleBn: string | null; text: string; textBn: string | null; isPublished: boolean };
export type ArticleList = { canWrite: boolean; items: { id: string; title: string; text: string; categoryId: string | null; category: string | null; isPublished: boolean; changedOn: string; helped: number; didNot: number }[] };
export type Article = { id: string; categoryId: string | null; title: string; text: string; changedOn: string; changedBy: string; isPublished: boolean; myVote: boolean | null; canVote: boolean; canWrite: boolean; data: ArticleData | null };
export type HelpNumbers = { count: number; open: number; answeredInTime: number | null; solvedInTime: number | null; reopened: number; stars: number | null; ratings: number };
export type HelpReport = { from: string; to: string; total: HelpNumbers; months: { month: string; count: number; solved: number }[]; categories: { key: string; name: string; numbers: HelpNumbers }[]; helpers: { key: string; name: string; numbers: HelpNumbers }[] };
export type HelpCategory = { name: string; nameBn: string | null; about: string | null; aboutBn: string | null; answerHours: number; solveHours: number; isConfidential: boolean; helpers: string[]; sharesOut: boolean; isRetired: boolean };
export type HelpReply = { id: string; data: { name: string; text: string; textBn: string | null; categoryId: string | null } };
export type DataRequest = {
  id: string; employmentId: string | null; name: string; wish: 'Copy' | 'Correct' | 'Delete' | 'Stop'; text: string; on: string; due: string; state: 'Open' | 'Done' | 'Refused'; answer: string | null; closedOn: string | null; closedBy: string | null; canAnswer: boolean;
};
export type HelpSettings = { hasMailbox: boolean; settings: { opens: string; closes: string; closeDays: number; emailCategoryId: string | null }; categories: { id: string; data: HelpCategory }[]; people: { userId: string; name: string }[] };

export type AssetState = 'InStock' | 'WithPerson' | 'InRepair' | 'Lost' | 'Retired';
export type Condition = 'New' | 'Good' | 'Worn' | 'Damaged';
export type ReportOutcome = 'NothingToDo' | 'Repair' | 'WrittenOff' | 'Found';
export type AssetReport = { id: string; kind: 'Damage' | 'Loss'; on: string; text: string; outcome: ReportOutcome | null; answer: string | null; toPay: number | null; paidOn: string | null };
export type HeldThing = {
  id: string; assetId: string; tag: string; name: string; serial: string | null; kind: string; isReturned: boolean; state: AssetState; givenOn: string; givenCondition: Condition; givenNote: string | null; dueBack: string | null; isConfirmed: boolean; returnedOn: string | null; reports: AssetReport[];
};
export type MyAssets = { canAsk: boolean; things: HeldThing[]; kinds: Named[]; requests: { id: string; categoryId: string; kind: string; reason: string; neededBy: string | null; state: 'Submitted' | 'Approved' | 'Given' | 'Cancelled'; status: RequestStatus | null; requestId: string }[] };
export type AssetList = {
  total: number; pageSize: number; kinds: (Named & { isRetired: boolean })[];
  items: { id: string; tag: string; name: string; serial: string | null; kind: string; state: AssetState; holderId: string | null; holder: string | null; place: string | null; nextService: string | null; warrantyUntil: string | null; seenOn: string | null }[];
};
export type AssetData = { name: string; serial: string | null; boughtOn: string | null; price: number | null; supplier: string | null; warrantyUntil: string | null; place: string | null; note: string | null; more?: Record<string, unknown> | null; };
export type OpenReport = AssetReport & { assetId: string; tag: string; asset: string; employmentId: string; name: string | null; settledBy: string | null; settledOn: string | null; canSettle: boolean };
export type AssetDetail = {
  id: string; tag: string; categoryId: string; kind: string; state: AssetState; holderId: string | null; holder: string | null; nextService: string | null; seenOn: string | null; seenBy: string | null; endedOn: string | null; endedWhy: string | null; data: AssetData; bookValue: number | null;
  handovers: { id: string; employmentId: string; name: string | null; givenOn: string; givenBy: string; givenCondition: Condition; givenNote: string | null; dueBack: string | null; confirmedAt: string | null; returnedOn: string | null; returnedTo: string | null; returnedCondition: Condition | null; returnedNote: string | null }[];
  reports: OpenReport[]; visits: { id: string; kind: 'Service' | 'Repair'; from: string; to: string | null; by: string | null; text: string; cost: number | null; result: string | null }[]; files: Named[]; serviceCost: number;
};
export type AssetsWaiting = { requests: { id: string; employmentId: string; name: string | null; kind: string; reason: string; neededBy: string | null; inStock: { id: string; tag: string; name: string }[] }[]; reports: OpenReport[] };
export type AssetOverview = {
  count: number; inStock: number; withPeople: number; inRepair: number; lost: number; price: number; bookValue: number; serviceDue: number; warrantyEnding: number; unconfirmed: number; serviceCost: number;
  kinds: { key: string; name: string; count: number; inStock: number; price: number; bookValue: number }[];
};
export type AssetKind = { name: string; nameBn: string | null; prefix: string; isReturned: boolean; canBeAsked: boolean; serviceMonths: number | null; lifeMonths: number | null; isRetired: boolean };
export type OpenPoint = { kind: 'asset' | 'assetPayment' | 'loan' | 'advance'; name: string; link: string | null };

export type EndingPaper = { employmentId: string; name: string; kind: DocumentKind; title: string; endsOn: string };
export type CompanyDocuments = {
  canEdit: boolean; isEmployee: boolean; ending: EndingPaper[];
  items: { id: string; title: string; folder: string | null; about: string | null; isRetired: boolean; reviewOn: string | null; current: { number: number; fileName: string; since: string } | null }[];
};
export type DocumentData = { title: string; titleBn: string | null; folder: string | null; about: string | null; audience: AudienceRule; reviewOn: string | null; isRetired: boolean };
export type CompanyDocument = { id: string; data: DocumentData; opened: number; versions: { number: number; fileName: string; note: string | null; addedBy: string; at: string }[] };
export type AccessLog = { total: number; pageSize: number; items: { id: string; kind: 'document' | 'letter' | 'employeeDocument' | 'analytics'; name: string; userId: string; userName: string; at: string; owner: string | null }[] };
export type LetterState = 'Asked' | 'Issued' | 'Refused' | 'Cancelled' | 'Revoked';
export type SignatureState = 'NotNeeded' | 'Waiting' | 'Signed' | 'Declined';
export type LetterRow = { id: string; employmentId: string; name: string | null; title: string; hasSalary: boolean; purpose: string | null; isBangla: boolean; askedOn: string; state: LetterState; answer: string | null; number: string | null; issuedOn: string | null; signature: SignatureState };
export type MyLetters = { canAsk: boolean; templates: Named[]; items: LetterRow[] };
export type LetterList = { total: number; pageSize: number; waiting: number; items: LetterRow[] };
export type IssuedLetter = {
  id: string; number: string; title: string; text: string; isBangla: boolean; state: LetterState; answer: string | null; issuedOn: string; issuedBy: string; signer: string | null; signerTitle: string | null; code: string; company: string; companyCode: string; employmentId: string; name: string | null;
  signature: SignatureState; signedAt: string | null; signedBy: string | null; seal: string | null; isSealIntact: boolean; declinedWhy: string | null; isMine: boolean; canRevoke: boolean;
};
export type LetterTemplate = { name: string; nameBn: string | null; text: string; textBn: string | null; canBeAsked: boolean; needsSignature: boolean; signer: string | null; signerTitle: string | null; isRetired: boolean };
export type LetterTemplates = { items: { id: string; data: LetterTemplate; hasSalary: boolean }[]; places: string[] };
export type LetterCheck = { company: string; number: string; title: string; issuedOn: string; state: LetterState; name: string | null; isSigned: boolean };
export type RecordKind = 'letters' | 'documentVersions' | 'accessLog' | 'employeeDocuments' | 'tickets' | 'discipline' | 'reports';
export type Retention = { canDelete: boolean; kinds: { kind: RecordKind; months: number | null; before: string | null; count: number }[]; runs: { id: string; kind: RecordKind; before: string; count: number; by: string; at: string }[] };
export type LegalHold = { id: string; employmentId: string; name: string | null; reason: string; from: string; by: string; liftedOn: string | null; liftedBy: string | null };
export type PaperReading = { kind: DocumentKind | null; title: string | null; endsOn: string | null; problem: string | null };

export type DutyArea = 'Labour' | 'Tax' | 'Safety' | 'Licence' | 'Data' | 'Other';
export type Frequency = 'Once' | 'Monthly' | 'EveryTwoMonths' | 'Quarterly' | 'HalfYearly' | 'Yearly';
export type DutyState = 'Open' | 'Done' | 'NotNeeded';
export type IncidentKind = 'Accident' | 'NearMiss' | 'Fire' | 'Security' | 'Data' | 'Other';
export type IncidentState = 'Reported' | 'Investigating' | 'Closed';
export type IncidentSeverity = 'Low' | 'Medium' | 'High' | 'Critical';
export type DisciplineState = 'Raised' | 'Dropped' | 'Noticed' | 'Answered' | 'Proposed' | 'Decided' | 'Appealed' | 'Final';
export type DisciplineOutcome = 'NoAction' | 'VerbalWarning' | 'WrittenWarning' | 'FinalWarning' | 'Suspension' | 'Dismissal';
export type MyCompliance = {
  isOfficer: boolean; isHandler: boolean; canRaise: boolean; isManagement: boolean; tasks: { id: string; title: string; due: string; isLate: boolean }[];
  incidents: { id: string; number: string; kind: IncidentKind; at: string; place: string; state: IncidentState; toDo: number }[];
  cases: { id: string; number: string; state: DisciplineState; noticedOn: string; answerBy: string | null; appealBy: string | null }[];
};
export type DutyCalendar = { late: number; items: { id: string; dutyId: string; title: string; area: DutyArea; source: string | null; due: string; owner: string | null; state: DutyState; isLate: boolean; doneOn: string | null; doneBy: string | null; note: string | null; files: number; needsProof: boolean }[] };
export type DutyData = { title: string; titleBn: string | null; about: string | null; area: DutyArea; source: string | null; frequency: Frequency; firstDue: string; ownerId: string; warnDays: number; needsProof: boolean; isRetired: boolean };
export type ReadyDuty = { key: string; title: string; about: string; source: string; area: DutyArea; frequency: Frequency; firstDue: string; isThere: boolean };
export type ContractorData = { name: string; work: string | null; licenceUntil: string | null; insuredUntil: string | null; from: string | null; until: string | null; ownerId: string | null; isRetired: boolean } & Record<string, unknown>;
export type ContractorRow = { id: string; data: ContractorData; people: number; withGaps: number };
export type ContractorPerson = { id: string; data: { name: string; job: string | null; phone: string | null; place: string | null; fitUntil: string | null } & Record<string, unknown>; isGone: boolean; gaps: ('Id' | 'Fit' | 'Trained' | 'Checked')[]; files: AttachedFile[] };
export type ContractorDetail = { id: string; data: ContractorData; owner: string | null; files: AttachedFile[]; people: ContractorPerson[] };
export type DutyRow = { id: string; data: DutyData; owner: string | null };
export type AttachedFile = Named & { addedBy: string; isShared: boolean };
export type DutyTask = { id: string; title: string; about: string | null; source: string | null; area: DutyArea; needsProof: boolean; due: string; state: DutyState; isLate: boolean; doneOn: string | null; doneBy: string | null; note: string | null; isOfficer: boolean; owner: string | null; files: AttachedFile[] };
export type IncidentList = { total: number; pageSize: number; items: { id: string; number: string; kind: IncidentKind; at: string; place: string; state: IncidentState; severity: IncidentSeverity; hurt: number; reportedBy: string; actionsOpen: number; actionsLate: number }[] };
export type IncidentDetail = {
  id: string; number: string; kind: IncidentKind; at: string; place: string; text: string; reportedBy: string; state: IncidentState; severity: IncidentSeverity; hurt: number; lostDays: number; cause: string | null; result: string | null; closedOn: string | null; closedBy: string | null; isOfficer: boolean; more?: Record<string, unknown> | null;
  actions: { id: string; text: string; ownerId: string; owner: string | null; due: string; doneOn: string | null; isLate: boolean; isMine: boolean }[]; files: AttachedFile[];
};
export type DisciplineList = { canSet: boolean; settings: { answerDays: number; appealDays: number; warningMonths: number }; items: { id: string; number: string; name: string | null; on: string; state: DisciplineState; outcome: DisciplineOutcome | null; answerBy: string | null; countsUntil: string | null; isLate: boolean }[] };
export type DisciplineCase = {
  id: string; number: string; employmentId: string; name: string | null; isMine: boolean; state: DisciplineState; on: string; text: string | null; raisedBy: string | null; notice: string | null; noticedOn: string | null; answerBy: string | null; answer: string | null; answeredOn: string | null;
  hearingAt: string | null; hearingPlace: string | null; hearingNotes: string | null; outcome: DisciplineOutcome | null; reason: string | null; requestId: string | null; requestStatus: RequestStatus | null; decidedOn: string | null; countsUntil: string | null; appealBy: string | null; canAppeal: boolean; appeal: string | null; appealAnswer: string | null; appealDecidedBy: string | null; canAnswerAppeal: boolean;
  earlier: { id: string; number: string; outcome: DisciplineOutcome; decidedOn: string; countsUntil: string }[]; files: AttachedFile[];
};
export type PolicyState = { policyId: string; title: string; version: number; since: string; needed: number; confirmed: number; missingCount: number; missing: { id: string; employeeNo: string; fullName: string; department: string }[] };
export type ComplianceOverview = {
  late: number; next30: number; inTime: number | null; policiesConfirmed: number | null; incidents: number; incidentsOpen: number; hurt: number; lostDays: number; daysSinceAccident: number | null;
  byKind: { kind: IncidentKind; count: number }[]; months: { month: string; count: number }[]; discipline: { total: number; open: number; outcomes: { outcome: DisciplineOutcome; count: number }[] } | null;
};

// Analytics
export type AnalyticsPart = { name: string; value: number | null };
export type AnalyticsTotals = { headcount: number; seats: number; joined: number; left: number; leftEarly: number; turnover: number | null; absentPercent: number | null; lateDays: number | null; overtimeHours: number | null; leaveDays: number; cost: number | null; costPerHead: number | null };
export type AnalyticsMonth = { month: string; headcount: number; joined: number; left: number; absentPercent: number | null; overtimeHours: number | null; leaveDays: number; cost: number | null };
export type AnalyticsUnit = { id: string; name: string; headcount: number; seats: number; joined: number; left: number; turnover: number | null; absentPercent: number | null; overtimeHours: number | null; cost: number | null; trainedPercent: number | null };
export type AnalyticsView = {
  from: string; to: string; unitId: string | null; unit: string | null; isMyPeople: boolean; currency: string; smallestGroup: number; hidesSmall: boolean; monthsInPeriod: number; attendanceMonths: number; costMonths: number;
  now: AnalyticsTotals; before: AnalyticsTotals; months: AnalyticsMonth[]; units: AnalyticsUnit[]; grades: AnalyticsPart[]; contracts: AnalyticsPart[]; service: AnalyticsPart[]; reasons: AnalyticsPart[]; leaveTypes: AnalyticsPart[] | null;
  genders: AnalyticsPart[] | null; ages: AnalyticsPart[] | null;
  hiring: { funnel: AnalyticsPart[]; channels: AnalyticsPart[]; hiredBy: AnalyticsPart[]; daysToHire: number | null; daysToFill: number | null; openJobs: number; openSeats: number; lateJobs: number } | null;
  training: { given: number; done: number; late: number; percent: number | null } | null; hasTime: boolean; hasCost: boolean;
};
export type AnalyticsChoices = { everybody: boolean; seesPay: boolean; keepsReports: boolean; keepsSettings: boolean; canExplain: boolean; units: { id: string; name: string; parentId: string | null }[] };
export type AnalyticsReading = { summary: string; points: string[]; questions: string[] };
export type ScenarioInput = { unitId: string | null; months: number; joinersPerMonth: number; leaversPercent: number; raisePercent: number; raiseInMonth: number };
export type Forecast = { headcount: number; costPerHead: number | null; currency: string; months: { month: string; headcount: number; joined: number; left: number; cost: number | null }[]; known: { month: string; joined: number; left: number }[]; suggested: ScenarioInput; cost: number | null; costUnchanged: number | null };
export type SavedScenario = { id: string; name: string; input: ScenarioInput; byName: string; at: string; canDelete: boolean };
export type ReportSection = 'Workforce' | 'Time' | 'Cost' | 'Hiring' | 'Training' | 'Diversity';
export type ReportPlanData = { name: string; unitId: string | null; sections: ReportSection[]; every: 'Month' | 'Quarter' | 'Year'; span: number; userIds: string[]; employmentIds: string[]; isActive: boolean };
export type ReportPlans = { items: { id: string; data: ReportPlanData; nextOn: string; byName: string }[]; people: { id: string; name: string }[]; accounts: { userId: string; name: string }[] };
export type MadeReport = { id: string; name: string; at: string };

export type CompanyData = Record<'name' | 'nameBn' | 'address' | 'addressBn' | 'phone' | 'email' | 'website' | 'registrationNo' | 'taxNo', string | null>;
export type CompanyHead = { info: CompanyData & { name: string }; logoId: string | null };
export type CompanySetup = { data: CompanyData; off: AreaKey[]; canBeOff: AreaKey[]; code: string; name: string; timeZone: string; address: string | null };
export type OwnRole = { id: string; name: string; nameBn: string | null; note: string | null; grants: Grant[]; unitIds: string[]; people: number; programs: number };
export type SecurityRules = {
  leastPassword: number; sessionHours: number; secondStep: 'Nobody' | 'Privileged' | 'Everybody'; onlySso: boolean;
  sso: { isOn: boolean; authority: string; clientId: string; claim: string; buttonText: string };
};
export type SecuritySetup = { data: SecurityRules; hasSsoSecret: boolean; accounts: number; withSecondStep: number };
export type SignInEventKind = 'SignedIn' | 'WrongPassword' | 'WrongCode' | 'Locked' | 'Refused' | 'PasswordChanged' | 'PasswordReset' | 'SecondStepOn' | 'SecondStepOff' | 'SecondStepReset'
  | 'RecoveryCodeUsed' | 'SignedOutEverywhere' | 'ProgramSignedIn' | 'ProgramRefused';
export type SignInEvents = { total: number; items: { id: string; kind: SignInEventKind; userId: string; address: string | null; detail: string | null; at: string }[] };
export type AppOffer = { secret: string; address: string };
export type MySecurity = { hasAccount: boolean; hasSecondStep: boolean; isNeeded: boolean; codesLeft: number; lastSignInAt: string | null; leastPassword: number };
export type ApiProgram = { id: string; clientId: string; name: string; roleId: string; isActive: boolean; expiresOn: string | null; lastUsedAt: string | null; oldSecretUntil: string | null };
export type Webhook = { id: string; name: string; address: string; events: string[]; isActive: boolean; failed: number; lastDeliveredAt: string | null };
export type WebhookDelivery = {
  id: string; kind: string; body: string; at: string; state: 'Waiting' | 'Delivered' | 'Failed'; tries: number; status: number | null; problem: string | null; nextAt: string | null; deliveredAt: string | null;
};
export type AuditRow = {
  id: number; at: string; userId: string; name: string | null; entity: string; entityId: string; action: string; closed: boolean; changes: { field: string; old: string | null; new: string | null }[];
};
export type SystemStatus = {
  program: { version: string | null; startedAt: string; memoryMegabytes: number };
  database: { milliseconds: number; edition: string; version: string; megabytes: number; updates: number; missing: number };
  work: { work: string; lastAt: string; lastGoodAt: string | null; milliseconds: number; problem: string | null }[];
};
export type SystemQueues = {
  email: { isOn: boolean; server: string | null; from: string | null; waiting: number; sent: number; failed: number; problems: { at: string; tries: number; problem: string }[] };
  hasVirusScan: boolean; hasMailbox: boolean; webhooks: { waiting: number; sent: number; failed: number }; assistant: { isOn: boolean; hasSearch: boolean; hasVectors: boolean; vectorsAnswer: boolean };
};
export type OwnFieldType = 'Text' | 'Number' | 'Date' | 'YesNo' | 'Choice';
export type OwnFieldData = {
  name: string; nameBn: string | null; type: OwnFieldType; options: { code: string; name: string; nameBn: string | null }[] | null; isRequired: boolean; showsToPerson: boolean; order: number; isActive: boolean;
};
export type OwnField = { id: string; code: string; data: OwnFieldData; used: number };
export type OwnValue = { id: string; code: string; name: string; type: OwnFieldType; isRequired: boolean; value: string | null; options: { code: string; name: string }[] };

export type MatterKind = 'Approval' | 'Task' | 'Probation' | 'Contract' | 'LastDay' | 'Document' | 'Paper' | 'Retirement' | 'Ticket' | 'Job' | 'Offer' | 'Training' | 'Duty' | 'IncidentAction' | 'GiveBack' | 'Service' | 'Payroll' | 'Settlement' | 'Benefit';
export type Matter = { kind: MatterKind; title: string; who: string | null; owner: string | null; due: string; link: string; count: number };
export type Found = { kind: 'Request' | 'Policy' | 'Course' | 'Article' | 'Ticket'; title: string; note: string | null; link: string; on: string | null };
export type RegisterCode = 'P' | 'L' | 'M' | '½' | 'V' | 'A' | 'H' | 'W';
export type RegisterRow = { id: string; employeeNo: string; fullName: string; department: string; days: { date: string; code: RegisterCode | null }[] };
export type SurveyFigure = { id: string; title: string; kind: string; closedOn: string; invited: number; answered: number; score: number | null };
export type Matters = { today: string; late: number; total: number; items: Matter[] };

export type PayrollOverview = {
  months: { id: string; month: string; state: RunState; totals: RunTotals }[];
  last: null | {
    id: string; month: string; state: RunState; totals: RunTotals; paidOn: string | null; hasAttendance: boolean; leftOut: number; before: { month: string; totals: RunTotals } | null;
    components: { name: string; kind: ComponentKind; amount: number; before: number | null }[]; departments: { department: string; people: number; cost: number; before: number | null }[];
    issues: { code: IssueCode; isError: boolean; count: number }[];
  };
};

export type ReportData = 'People' | 'Movements' | 'Leave' | 'Attendance' | 'Cost' | 'Training' | 'Hiring';
export type ColumnType = 'Text' | 'Number' | 'Money' | 'Date' | 'YesNo';
export type FilterOp = 'Is' | 'IsNot' | 'Contains' | 'AtLeast' | 'AtMost';
export type MeasureHow = 'Count' | 'Sum' | 'Average';
export type ReportColumn = { key: string; type: ColumnType };
export type ReportSpec = {
  data: ReportData; months: number; columns: string[]; filters: { column: string; op: FilterOp; value: string }[]; groupBy: string[]; measures: { how: MeasureHow; column: string | null }[]; sortBy: string | null; isDescending: boolean;
};
export type BuiltReport = { from: string; to: string; currency: string; columns: ReportColumn[]; rows: (string | number | boolean | null)[][]; total: number; records: number };
export type SavedReport = { id: string; name: string; spec: ReportSpec; isShared: boolean; byName: string; isMine: boolean };
export type Board = { isStarted: boolean; counts: { status: DayStatus; count: number }[]; late: number };
export type Raise = {
  id: string; name: string; from: string; due: string; budgetPercent: number; roundTo: number; minServiceMonths: number; guide: { rating: number; least: number; most: number }[]; state: 'Proposing' | 'Checking' | 'Sent';
  requestId: string | null; request: 'Pending' | 'Returned' | 'Rejected' | 'Approved' | 'Withdrawn' | null;
};
export type RaiseBook = { rounds: Raise[]; cycle: string | null; scale: { value: number; name: string }[] };
export type RaiseRow = {
  employmentId: string; employeeNo: string; name: string; position: string; department: string; grade: string; rating: number | null; ratingName: string | null; least: number | null; most: number | null; percent: number | null; note: string | null;
  byName: string | null; isTooNew: boolean; isMe: boolean; gross: number | null; newGross: number | null; lowest: number | null; highest: number | null; hasSalary: boolean;
};
export type NineBoxData = {
  cycle: string | null;
  people: { id: string; employeeNo: string; fullName: string; position: string; department: string; rating: string | null; performance: 1 | 2 | 3 | null; potential: 1 | 2 | 3 | null; note: string | null; on: string | null; byName: string | null }[];
};
export type Talk = {
  id: string; employmentId: string; employee: string; leader: string; isMine: boolean; on: string; text: string; own: string | null; steps: { what: string; isDone: boolean }[]; nextOn: string | null; answer: string | null;
};
export type TalkBook = { team: { id: string; name: string; last: string | null }[]; talks: Talk[] };

export type SetupKey = 'company' | 'logo' | 'areas' | 'keyPeople' | 'secondStep' | 'units' | 'grades' | 'positions' | 'personForm' | 'employees' | 'taskLists' | 'holidays' | 'leaveRules' | 'clocks'
  | 'payRules' | 'payBank' | 'salaries' | 'approvalSteps' | 'policies' | 'letters' | 'accounts' | 'email';
/** `isSeen`: only a person can say that it is done. */
export type SetupStep = { key: SetupKey; link: string; count: number | null; isSeen: boolean; isDone: boolean; mark: { byName: string; on: string } | null };
export type FlawKind = 'NoPhone' | 'NoEmail' | 'NoBirthday' | 'NoNationalId' | 'NoAddress' | 'NoEmergency' | 'TooYoung' | 'NoManager' | 'ManagerLeft' | 'SameNationalId' | 'SameEmail' | 'SamePhone'
  | 'NoHead' | 'NoSalary' | 'OutsideBand' | 'NoAccount' | 'SameAccount' | 'NoUser' | 'LeftWithUser';
export type DataCheck = { people: number; kinds: { kind: FlawKind; count: number; items: { name: string; link: string; other: string | null }[] }[] };
