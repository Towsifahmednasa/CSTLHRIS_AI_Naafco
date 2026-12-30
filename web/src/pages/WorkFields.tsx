import { useState } from 'react';
import { api, type Contract, type ContractTerms, type Employee, type WorkDetails } from '../api';
import { useI18n } from '../i18n';
import { Check, Field, FormDialog, PersonPicker, useSave, type Choice } from '../ui';

export const categories = ['Management', 'Officer', 'Staff', 'Worker'] as const;
export const workPlaces = ['OnSite', 'Hybrid', 'Remote', 'Field'] as const;

const text = (form: FormData, name: string) => (form.get(name) as string)?.trim() || null;
const number = (form: FormData, name: string) => (form.get(name) ? Number(form.get(name)) : null);

export const readTerms = (form: FormData): ContractTerms => ({
  number: text(form, 'ctNumber'), signedOn: text(form, 'signedOn'), category: text(form, 'category') as ContractTerms['category'], workPlace: text(form, 'workPlace') as ContractTerms['workPlace'],
  weeklyHours: number(form, 'weeklyHours'), fullTimePercent: number(form, 'fullTimePercent'), companyNoticeDays: number(form, 'companyNoticeDays'), employeeNoticeDays: number(form, 'employeeNoticeDays'),
  mayWorkElsewhere: form.has('mayWorkElsewhere'), hasNonCompete: form.has('hasNonCompete'),
});

export function TermsInputs({ start = {} }: { start?: Partial<ContractTerms> }) {
  const { t } = useI18n();
  return (
    <>
      <Field label={t('ct.number')}><input name="ctNumber" maxLength={50} defaultValue={start.number ?? ''} /></Field>
      <Field label={t('ct.signedOn')}><input name="signedOn" type="date" defaultValue={start.signedOn ?? ''} /></Field>
      <Field label={t('ct.category')}><select name="category" defaultValue={start.category ?? ''}><option value="">–</option>{categories.map((x) => <option key={x} value={x}>{t(`ct.category.${x}`)}</option>)}</select></Field>
      <Field label={t('ct.workPlace')}><select name="workPlace" defaultValue={start.workPlace ?? ''}><option value="">–</option>{workPlaces.map((x) => <option key={x} value={x}>{t(`ct.workPlace.${x}`)}</option>)}</select></Field>
      <Field label={t('ct.weeklyHours')}><input name="weeklyHours" type="number" min={1} max={84} step="0.5" defaultValue={start.weeklyHours ?? ''} /></Field>
      <Field label={t('ct.fullTimePercent')}><input name="fullTimePercent" type="number" min={1} max={100} defaultValue={start.fullTimePercent ?? ''} /></Field>
      <Field label={t('ct.companyNotice')}><input name="companyNoticeDays" type="number" min={0} max={365} defaultValue={start.companyNoticeDays ?? ''} /></Field>
      <Field label={t('ct.employeeNotice')}><input name="employeeNoticeDays" type="number" min={0} max={365} defaultValue={start.employeeNoticeDays ?? ''} /></Field>
      <Check name="mayWorkElsewhere" on={start.mayWorkElsewhere}>{t('ct.mayWorkElsewhere')}</Check>
      <Check name="hasNonCompete" on={start.hasNonCompete}>{t('ct.hasNonCompete')}</Check>
    </>
  );
}

export function TermsDialog({ id, contract, onClose }: { id: string; contract: Contract; onClose: () => void }) {
  const { t } = useI18n();
  const save = useSave((form) => api.put(`/employees/${id}/contracts/${contract.id}/terms`, readTerms(form)), onClose);
  return <FormDialog title={t('ct.title')} submit={t('save')} onClose={onClose} error={save.error} busy={save.isPending} onSubmit={(form) => save.mutate(form)}><TermsInputs start={contract.terms ?? {}} /></FormDialog>;
}

const workTexts = ['workEmail', 'workPhone', 'extension', 'building', 'floor', 'desk'] as const;

export const readWork = (form: FormData, other: Choice | null, partner: Choice | null): WorkDetails => ({
  ...(Object.fromEntries(workTexts.map((k) => [k, text(form, k)])) as Pick<WorkDetails, (typeof workTexts)[number]>), seniorityFrom: text(form, 'seniorityFrom'), otherManagerId: other?.id ?? null, hrPartnerId: partner?.id ?? null,
});

export function WorkInputs({ start, other, partner, onOther, onPartner }: { start?: WorkDetails; other: Choice | null; partner: Choice | null; onOther: (c: Choice | null) => void; onPartner: (c: Choice | null) => void }) {
  const { t } = useI18n();
  return (
    <>
      {workTexts.map((k) => <Field key={k} label={t(`wd.${k}`)}><input name={k} maxLength={k === 'workEmail' || k === 'building' ? 200 : 50} type={k === 'workEmail' ? 'email' : k === 'workPhone' ? 'tel' : 'text'} defaultValue={start?.[k] ?? ''} /></Field>)}
      <Field label={t('wd.seniorityFrom')}><input name="seniorityFrom" type="date" defaultValue={start?.seniorityFrom ?? ''} /></Field>
      <PersonPicker label={t('wd.otherManager')} value={other} onChange={onOther} />
      <PersonPicker label={t('wd.hrPartner')} value={partner} onChange={onPartner} />
    </>
  );
}

export function WorkDialog({ employee: e, onClose }: { employee: Employee; onClose: () => void }) {
  const { t } = useI18n();
  const [other, setOther] = useState<Choice | null>(e.work.otherManagerId ? { id: e.work.otherManagerId, name: e.otherManager ?? '' } : null);
  const [partner, setPartner] = useState<Choice | null>(e.work.hrPartnerId ? { id: e.work.hrPartnerId, name: e.hrPartner ?? '' } : null);
  const save = useSave((form) => api.put(`/employees/${e.id}/work`, {
    work: readWork(form, other, partner), retiresOn: form.get('retiresOn') || null, mayReturn: form.get('mayReturn') ? form.get('mayReturn') === 'yes' : null, mayReturnNote: form.get('mayReturnNote') || null,
  }), onClose);
  return (
    <FormDialog title={t('wd.title')} submit={t('save')} onClose={onClose} error={save.error} busy={save.isPending} onSubmit={(form) => save.mutate(form)}>
      <WorkInputs start={e.work} other={other} partner={partner} onOther={setOther} onPartner={setPartner} />
      <Field label={t('wd.retiresOn')}><input name="retiresOn" type="date" defaultValue={e.retiresOn ?? ''} /></Field>
      <Field label={t('wd.mayReturn')}><select name="mayReturn" defaultValue={e.mayReturn === null ? '' : e.mayReturn ? 'yes' : 'no'}><option value="">–</option><option value="yes">{t('yes')}</option><option value="no">{t('no')}</option></select></Field>
      <div className="wide"><Field label={t('wd.mayReturnNote')}><input name="mayReturnNote" maxLength={500} defaultValue={e.mayReturnNote ?? ''} /></Field><p className="hint">{t('wd.mayReturnHint')}</p></div>
    </FormDialog>
  );
}
