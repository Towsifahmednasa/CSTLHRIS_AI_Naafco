import { useState } from 'react';
import { useNavigate, useSearchParams } from 'react-router-dom';
import { api, useApi, type Change, type Employee, type Position, type Job, type Reason, type RequestDetail } from '../api';
import { useI18n } from '../i18n';
import { Card, ErrorNote, Facts, Field, Loaded, Page, PersonPicker, newId, today, useMessage, useSend, type Choice } from '../ui';
import { Compare } from './Approvals';
import { PositionField } from './Employees';

type Draft = {
  employee: Choice | null; event: 'Transfer' | 'Promotion' | 'ManagerChange'; reasonCode: string; positionId: string; manager: Choice | null; effectiveFrom: string; note: string;
};

const empty: Draft = { employee: null, event: 'Transfer', reasonCode: '', positionId: '', manager: null, effectiveFrom: today(), note: '' };

/** Opens empty, for one employee (?employee=), or with a returned request to correct (?request=). */
export function ChangeRequest() {
  const [params] = useSearchParams();
  const [requestId, employeeId] = [params.get('request'), params.get('employee')];
  const request = useApi<RequestDetail>(`/approvals/${requestId}`, !!requestId);
  const employee = useApi<Employee>(`/employees/${employeeId}`, !!employeeId);
  if (requestId)
    return (
      <Loaded query={request}>{(r) => {
        const { change, after } = r.payload as { change: Change; after: Job };
        return <Wizard key={requestId} requestId={requestId} start={{
          employee: { id: change.employmentId, name: r.subjectName }, event: change.event as Draft['event'], reasonCode: change.reasonCode,
          positionId: change.newPositionId, manager: change.newManagerId ? { id: change.newManagerId, name: after.manager! } : null,
          effectiveFrom: change.effectiveFrom, note: change.note ?? '',
        }} />;
      }}</Loaded>
    );
  if (employeeId)
    return <Loaded query={employee}>{(e) => <Wizard key={e.id} start={{ ...empty, employee: { id: e.id, name: e.fullName } }} />}</Loaded>;
  return <Wizard key="new" start={empty} />;
}

function Wizard({ start, requestId }: { start: Draft; requestId?: string }) {
  const { t, date, label } = useI18n();
  const message = useMessage();
  const navigate = useNavigate();
  const [step, setStep] = useState(0);
  const [draft, setDraft] = useState(start);
  // The same key when the button is pressed twice, so the request is made once.
  const [key] = useState(() => newId());
  const set = (values: Partial<Draft>) => setDraft({ ...draft, ...values });
  const reasons = useApi<Reason[]>('/event-reasons');
  const positions = useApi<Position[]>('/organization/positions');
  const employee = useApi<Employee>(`/employees/${draft.employee?.id}`, !!draft.employee);
  const send = useSend(
    (body: Change) => requestId
      ? api.post<{ requestId: string }>(`/employee-changes/${requestId}/resubmit`, body)
      : api.post<{ requestId: string }>('/employee-changes', body, { 'Idempotency-Key': key }),
    (result) => {
      message(t('sent'));
      navigate(`/approvals/${result.requestId}`);
    });

  const names = [t('stepWho'), t('stepNew'), t('stepReview')];
  const now = employee.data?.history[0];
  // A new manager alone leaves the person where they are.
  const positionId = draft.event === 'ManagerChange' ? (now?.positionId ?? '') : draft.positionId;
  const position = positions.data?.find((p) => p.id === positionId);
  const reason = reasons.data?.find((r) => r.event === draft.event && r.code === draft.reasonCode);
  const submit = () => {
    if (step < 2) setStep(step + 1);
    else send.mutate({
      employmentId: draft.employee!.id, event: draft.event, newPositionId: positionId, newManagerId: draft.manager?.id ?? null,
      effectiveFrom: draft.effectiveFrom, reasonCode: draft.reasonCode, note: draft.note.trim() || null,
    });
  };
  return (
    <Page title={t('change')} note={draft.employee?.name}>
      <ol className="wizard">{names.map((name, i) => <li key={name} aria-current={i === step ? 'step' : undefined} className={i < step ? 'done' : ''}>{name}</li>)}</ol>
      <form onSubmit={(event) => { event.preventDefault(); submit(); }}>
        <Card title={names[step]}>
          {step === 0 && (
            <div className="form">
              <PersonPicker own label={t('employee')} value={draft.employee} disabled={!!requestId}
                onChange={(employee) => set({ employee, positionId: '', manager: null })} />
              <Field label={t('event')}>
                <select value={draft.event} disabled={!!requestId} onChange={(e) => set({ event: e.target.value as Draft['event'], reasonCode: '' })}>
                  <option value="Transfer">{t('Transfer')}</option><option value="Promotion">{t('Promotion')}</option><option value="ManagerChange">{t('ManagerChange')}</option>
                </select>
              </Field>
              <Field label={t('reason')}>
                <select required value={draft.reasonCode} onChange={(e) => set({ reasonCode: e.target.value })}>
                  <option value="">{t('choose')}</option>
                  {reasons.data?.filter((r) => r.event === draft.event).map((r) => <option key={r.code} value={r.code}>{label(`reason.${r.code}`, r.name)}</option>)}
                </select>
              </Field>
            </div>
          )}
          {step === 1 && (
            <div className="form">
              {draft.event !== 'ManagerChange' && <PositionField name="position" label={t('newPosition')} value={draft.positionId} onChange={(positionId) => set({ positionId })} />}
              <PersonPicker label={t('newManager')} value={draft.manager} onChange={(manager) => set({ manager })} />
              <Field label={t('effectiveDate')}><input type="date" required value={draft.effectiveFrom} onChange={(e) => set({ effectiveFrom: e.target.value })} /></Field>
              <div className="wide"><Field label={t('note')}><textarea maxLength={1000} value={draft.note} onChange={(e) => set({ note: e.target.value })} /></Field></div>
            </div>
          )}
          {step === 2 && now && position && (
            <>
              <Facts items={[
                [t('employee'), draft.employee!.name], [t('event'), t(draft.event)],
                [t('reason'), reason && label(`reason.${reason.code}`, reason.name)], [t('effectiveDate'), date(draft.effectiveFrom)], [t('note'), draft.note],
              ]} />
              <Compare before={now} after={{ position: position.title, department: position.department, grade: position.grade, manager: draft.manager?.name ?? null }} />
              <p className="hint">{t('afterAll')}</p>
            </>
          )}
          <ErrorNote error={send.error ?? employee.error} />
          <div className="actions end">
            {step > 0 && <button type="button" onClick={() => { send.reset(); setStep(step - 1); }}>{t('back')}</button>}
            <button className="primary" disabled={send.isPending || !employee.data || !reasons.data || !positions.data}>{step < 2 ? t('next') : t('submit')}</button>
          </div>
        </Card>
      </form>
    </Page>
  );
}
