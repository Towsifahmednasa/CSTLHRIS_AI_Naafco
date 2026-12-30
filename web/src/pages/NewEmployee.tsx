import { useState } from 'react';
import { Link, useNavigate } from 'react-router-dom';
import { api, useApi, type EmploymentType, type Position, type Reason } from '../api';
import { useI18n } from '../i18n';
import { Card, ErrorNote, Field, Page, PersonPicker, today, useMessage, useSend, type Choice } from '../ui';
import { employmentTypes, PositionField } from './Employees';
import { emptyPerson, listsOf, PersonInputs, readPerson } from './PersonFields';
import { readTerms, readWork, TermsInputs, WorkInputs } from './WorkFields';

/** Everything about somebody new on one page: the job, the contract and the person. */
export function NewEmployee() {
  const { t, label } = useI18n();
  const message = useMessage();
  const navigate = useNavigate();
  const reasons = useApi<Reason[]>('/event-reasons');
  const positions = useApi<Position[]>('/organization/positions');
  const [manager, setManager] = useState<Choice | null>(null);
  const [other, setOther] = useState<Choice | null>(null);
  const [partner, setPartner] = useState<Choice | null>(null);
  const [type, setType] = useState<EmploymentType>('Permanent');
  const [lists, setLists] = useState(listsOf(emptyPerson));
  const [positionId, setPositionId] = useState('');
  const position = positions.data?.find((p) => p.id === positionId);
  const send = useSend((body: object) => api.post<{ id: string }>('/employees/full', body), ({ id }) => { message(t('saved')); navigate(`/employees/${id}`); });
  const submit = (form: FormData) => {
    const text = (name: string) => (form.get(name) as string)?.trim() || null;
    const personal = readPerson(form, lists);
    send.mutate({
      hire: {
        employeeNo: text('employeeNo'), fullName: text('fullName'), fullNameBn: text('fullNameBn'), email: text('email'), phone: text('phone'), hireDate: text('hireDate'), positionId, managerId: manager?.id ?? null,
        reasonCode: text('reasonCode'), employmentType: type, contractUntil: text('contractUntil'), probationMonths: Number(form.get('probationMonths')),
      },
      personal, terms: readTerms(form), work: readWork(form, other, partner),
    });
  };
  return (
    <>
      <Link to="/employees">{t('backToList')}</Link>
      <Page title={t('newEmployee')} note={t('pf.newNote')}>
        <form className="long-form" onSubmit={(event) => { event.preventDefault(); submit(new FormData(event.currentTarget)); }}>
          <Card title={t('jobInfo')}>
            <div className="form">
              <Field label={`${t('employeeNo')} *`}><input name="employeeNo" required maxLength={200} /></Field>
              <PositionField name="positionId" label={`${t('position')} *`} value={positionId} onChange={setPositionId} />
              <PersonPicker label={t('manager')} value={manager} onChange={setManager} />
              <Field label={`${t('hireDate')} *`}><input name="hireDate" type="date" required defaultValue={today()} /></Field>
              <Field label={`${t('employmentType')} *`}>
                <select value={type} onChange={(e) => setType(e.target.value as EmploymentType)}>{employmentTypes.map((x) => <option key={x} value={x}>{t(x)}</option>)}</select>
              </Field>
              {type !== 'Permanent' && <Field label={t('contractUntil')}><input name="contractUntil" type="date" required={type === 'FixedTerm'} /></Field>}
              <Field label={`${t('probationMonths')} *`}><input key={positionId} name="probationMonths" type="number" required min={0} max={36} defaultValue={position?.more?.probationMonths ?? 6} /></Field>
              <Field label={`${t('reason')} *`}>
                <select name="reasonCode" required>
                  <option value="">{t('choose')}</option>
                  {reasons.data?.filter((r) => r.event === 'Hire').map((r) => <option key={r.code} value={r.code}>{label(`reason.${r.code}`, r.name)}</option>)}
                </select>
              </Field>
            </div>
          </Card>
          <Card title={t('ct.title')}><div className="form" key={positionId}><TermsInputs start={{ weeklyHours: position?.more?.weeklyHours, workPlace: position?.more?.workPlace }} /></div></Card>
          <Card title={t('wd.title')}><div className="form"><WorkInputs other={other} partner={partner} onOther={setOther} onPartner={setPartner} /></div></Card>
          <Card title={t('personal')}><div className="form"><PersonInputs start={emptyPerson} lists={lists} onLists={setLists} /></div></Card>
          <div className="save-bar">
            <ErrorNote error={send.error ?? reasons.error} />
            <Link className="button" to="/employees">{t('cancel')}</Link><button className="primary" disabled={send.isPending}>{t('save')}</button>
          </div>
        </form>
      </Page>
    </>
  );
}
