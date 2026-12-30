import { useState, type ReactNode } from 'react';
import { useI18n } from './i18n';
import { Check, Field, useMoney } from './ui';

/** One extra field of a record. Its name on the screen is the text "<form>.<name>", and that of an option is "<form>.<name>.<option>". */
type Entry = { name: string; kind?: 'text' | 'long' | 'number' | 'money' | 'date' | 'yes' | 'choice'; max?: number; options?: readonly string[]; step?: string; required?: boolean };
export type More = Record<string, unknown>;

const places = ['OnSite', 'Hybrid', 'Remote', 'Field'] as const;
const employments = ['Permanent', 'FixedTerm', 'Temporary', 'Intern'] as const;

const forms = {
  posMore: [
    { name: 'kind', kind: 'choice', required: true, options: ['Regular', 'Temporary', 'Seasonal', 'Project'] }, { name: 'workPlace', kind: 'choice', options: places }, { name: 'weeklyHours', kind: 'number', max: 84, step: '0.5' },
    { name: 'probationMonths', kind: 'number', max: 36 }, { name: 'fundedUntil', kind: 'date' }, { name: 'isCritical', kind: 'yes' }, { name: 'needsClearance', kind: 'yes' },
    { name: 'description', kind: 'long', max: 8000 }, { name: 'requirements', kind: 'long', max: 4000 },
  ],
  placeMore: [
    { name: 'address', max: 500 }, { name: 'district' }, { name: 'postCode', max: 50 }, { name: 'country' }, { name: 'phone', max: 50 }, { name: 'note', max: 500 },
  ],
  listMore: [{ name: 'note', kind: 'long', max: 500 }],
  reqMore: [
    { name: 'cause', kind: 'choice', options: ['NewSeat', 'Replacement', 'Growth', 'Project'] }, { name: 'replaces' }, { name: 'employmentType', kind: 'choice', options: employments }, { name: 'workPlace', kind: 'choice', options: places },
    { name: 'weeklyHours', kind: 'number', max: 84, step: '0.5' }, { name: 'minYears', kind: 'number', max: 60 }, { name: 'minSalary', kind: 'money' }, { name: 'maxSalary', kind: 'money' }, { name: 'showsSalary', kind: 'yes' },
    { name: 'education', max: 500 }, { name: 'benefits', kind: 'long', max: 2000 },
  ],
  offerMore: [
    { name: 'employmentType', kind: 'choice', options: employments }, { name: 'contractUntil', kind: 'date' }, { name: 'probationMonths', kind: 'number', max: 36 }, { name: 'signingBonus', kind: 'money' },
    { name: 'allowances', max: 1000 }, { name: 'benefits', kind: 'long', max: 2000 },
  ],
  leaveMore: [{ name: 'phone', max: 50 }, { name: 'address', max: 500 }, { name: 'handOver', kind: 'long', max: 1000 }],
  tripMore: [
    { name: 'isAbroad', kind: 'yes' }, { name: 'needsTicket', kind: 'yes' }, { name: 'needsHotel', kind: 'yes' }, { name: 'needsCar', kind: 'yes' }, { name: 'needsVisa', kind: 'yes' }, { name: 'needsInsurance', kind: 'yes' },
    { name: 'meets' }, { name: 'project' }, { name: 'note', kind: 'long', max: 1000 },
  ],
  lineMore: [{ name: 'seller' }, { name: 'sellerTaxNo', max: 50 }, { name: 'receiptNo', max: 50 }, { name: 'place' }, { name: 'kilometres', kind: 'number', max: 100000, step: '0.1' }, { name: 'people', max: 500 }],
  profMore: [{ name: 'accountName' }, { name: 'swiftCode', max: 200 }, { name: 'fundNo' }, { name: 'fundSince', kind: 'date' }, { name: 'insuranceNo' }],
  assetMore: [
    { name: 'maker' }, { name: 'model' }, { name: 'orderNo', max: 50 }, { name: 'invoiceNo', max: 50 }, { name: 'costCentre' }, { name: 'insuredUntil', kind: 'date' }, { name: 'policyNo', max: 50 },
  ],
  helpMore: [
    { name: 'channel', kind: 'choice', required: true, options: ['Phone', 'Email', 'Visit', 'Web'] }, { name: 'reach', kind: 'choice', required: true, options: ['One', 'Team', 'Everybody'] }, { name: 'phone', max: 50 }, { name: 'place' }, { name: 'bestTime' }, { name: 'neededBy', kind: 'date' },
  ],
  courseMore: [{ name: 'provider' }, { name: 'level', max: 50 }, { name: 'language', max: 50 }, { name: 'credits', kind: 'number', step: '0.5' }, { name: 'cost', kind: 'money' }],
  classMore: [{ name: 'contact' }, { name: 'bring', kind: 'long', max: 1000 }],
  firmMore: [
    { name: 'work' }, { name: 'contact' }, { name: 'phone', max: 50 }, { name: 'email' }, { name: 'address', max: 500 }, { name: 'taxNo', max: 50 }, { name: 'licenceNo', max: 100 }, { name: 'licenceUntil', kind: 'date' }, { name: 'insuredUntil', kind: 'date' }, { name: 'from', kind: 'date' }, { name: 'until', kind: 'date' },
  ],
  workerMore: [
    { name: 'idNo', max: 50 }, { name: 'phone', max: 50 }, { name: 'job' }, { name: 'place' }, { name: 'from', kind: 'date' }, { name: 'until', kind: 'date' }, { name: 'fitUntil', kind: 'date' }, { name: 'trainedOn', kind: 'date' }, { name: 'checkedOn', kind: 'date' },
  ],
  incMore: [
    { name: 'hurtPeople', max: 500 }, { name: 'injury' }, { name: 'bodyPart' }, { name: 'treatment', max: 500 }, { name: 'witnesses', max: 500 }, { name: 'equipment' }, { name: 'doneAtOnce', kind: 'long', max: 1000 },
    { name: 'mustTellAuthority', kind: 'yes' }, { name: 'toldAuthorityOn', kind: 'date' }, { name: 'authorityNo', max: 50 },
  ],
} satisfies Record<string, readonly Entry[]>;
type FormName = keyof typeof forms;
const entriesOf = (form: FormName, without: string[] = []) => (forms[form] as readonly Entry[]).filter((e) => !without.includes(e.name));

/** The names in the form carry the name of the group, so that they never meet another field. */
const inputName = (form: FormName, entry: Entry) => `${form}.${entry.name}`;

/** What was typed into these fields. */
export function readMore(form: FormName, data: FormData, start: More | null | undefined = {}): More {
  const read = (e: Entry) => {
    const text = (data.get(inputName(form, e)) as string | null)?.trim() || null;
    return e.kind === 'yes' ? data.has(inputName(form, e)) : text && (e.kind === 'number' || e.kind === 'money') ? Number(text) : text;
  };
  return { ...start, ...Object.fromEntries(entriesOf(form).map((e) => [e.name, read(e)])) };
}

export function MoreInputs({ form, start, without }: { form: FormName; start?: More | null; without?: string[] }) {
  const { t, label } = useI18n();
  return (
    <>
      {entriesOf(form, without).map((e) => {
        const name = inputName(form, e);
        const text = label(name, name);
        const value = start?.[e.name];
        const shown = value === null || value === undefined ? '' : String(value);
        if (e.kind === 'yes') return <Check key={name} name={name} on={value === true}>{text}</Check>;
        if (e.kind === 'long') return <div key={name} className="wide"><Field label={text}><textarea name={name} rows={2} maxLength={e.max} defaultValue={shown} /></Field></div>;
        if (e.kind === 'choice') return <Field key={name} label={text}><select name={name} defaultValue={shown}>{!e.required && <option value="">{t('notChosen')}</option>}{e.options!.map((o) => <option key={o} value={o}>{label(`${name}.${o}`, o)}</option>)}</select></Field>;
        if (e.kind === 'date') return <Field key={name} label={text}><input name={name} type="date" defaultValue={shown} /></Field>;
        if (e.kind === 'number' || e.kind === 'money') return <Field key={name} label={text}><input name={name} type="number" min={0} max={e.max} step={e.step ?? (e.kind === 'money' ? '0.01' : undefined)} defaultValue={shown} /></Field>;
        return <Field key={name} label={text}><input name={name} maxLength={e.max ?? 200} defaultValue={shown} /></Field>;
      })}
    </>
  );
}

/** The same fields folded away, for a form that is long enough. They open by themselves when something is filled in. */
export function MoreFolded({ form, start, title, without, children }: { form: FormName; start?: More | null; title?: string; without?: string[]; children?: ReactNode }) {
  const { t } = useI18n();
  const [isOpen] = useState(() => entriesOf(form, without).some((e) => !!start?.[e.name]));
  return (
    <details className="wide more" open={isOpen}>
      <summary>{title ?? t('moreFields')}</summary>
      <div className="form">{children}<MoreInputs form={form} start={start} without={without} /></div>
    </details>
  );
}

/** The filled fields, as lines for Facts. */
export function useMoreFacts() {
  return useMoreFactsIn(useMoney());
}

/** The same for a page without sign-in, which has to bring its own money. */
export function useMoreFactsIn(money: (value: number) => string) {
  const { t, n, date, label } = useI18n();
  return (form: FormName, value: unknown): [string, ReactNode][] => entriesOf(form).flatMap((e): [string, ReactNode][] => {
    const name = inputName(form, e);
    const x = (value as More | null | undefined)?.[e.name];
    if (x === null || x === undefined || x === '' || x === false) return [];
    const shown = e.kind === 'yes' ? t('yes') : e.kind === 'date' ? date(String(x)) : e.kind === 'money' ? money(Number(x)) : e.kind === 'number' ? n(Number(x)) : e.kind === 'choice' ? label(`${name}.${x}`, String(x)) : String(x);
    return [[label(name, name), shown]];
  });
}
