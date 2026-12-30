import { useState } from 'react';
import { useApi, type EmergencyContact, type FieldUse, type Personal, type PersonForm } from '../api';
import { useI18n } from '../i18n';
import { Card, Facts, Field } from '../ui';

type Kind = 'text' | 'date' | 'email' | 'tel' | 'number' | 'check' | 'long' | 'choice';
type Column = { key: string; kind?: Kind; options?: readonly string[]; prefix?: string; required?: boolean; max?: number; label?: string };
type Row = Record<string, unknown>;

export const relations = ['Spouse', 'Son', 'Daughter', 'Father', 'Mother', 'Brother', 'Sister', 'Other'] as const;
const papers = ['Passport', 'DrivingLicence', 'BirthCertificate', 'TaxNumber', 'WorkPermit', 'Visa', 'ProfessionalLicence', 'Other'] as const;
const levels = ['Primary', 'Secondary', 'HigherSecondary', 'Diploma', 'Bachelor', 'Master', 'Doctorate', 'Professional', 'Other'] as const;
const fluency = ['Basic', 'Good', 'Fluent', 'Native'] as const;
const genders = ['Female', 'Male', 'Other'] as const;

/** Every single value of a person, in the groups that the page shows. */
const groups: { title: 'pf.name' | 'pf.birth' | 'pf.identity' | 'pf.contact' | 'presentAddress' | 'permanentAddress'; fields: (Column & { key: keyof Personal })[] }[] = [
  { title: 'pf.name', fields: [{ key: 'title', max: 50 }, { key: 'fullName', required: true }, { key: 'fullNameBn' }, { key: 'givenName' }, { key: 'familyName' }, { key: 'knownAs' }, { key: 'fatherName' }, { key: 'motherName' }] },
  { title: 'pf.birth', fields: [
    { key: 'dateOfBirth', kind: 'date' }, { key: 'birthPlace' }, { key: 'birthCountry' }, { key: 'gender', kind: 'choice', options: genders }, { key: 'maritalStatus', kind: 'choice', options: ['Single', 'Married', 'Divorced', 'Widowed'] },
    { key: 'marriedSince', kind: 'date' }, { key: 'bloodGroup', max: 10 }, { key: 'religion' }, { key: 'disability', max: 500 }] },
  { title: 'pf.identity', fields: [{ key: 'nationalId', max: 50 }, { key: 'nationality', max: 100 }, { key: 'secondNationality' }, { key: 'preferredLanguage' }] },
  { title: 'pf.contact', fields: [{ key: 'email', kind: 'email' }, { key: 'privateEmail', kind: 'email' }, { key: 'phone', kind: 'tel', max: 50 }, { key: 'secondPhone', kind: 'tel', max: 50 }] },
  { title: 'presentAddress', fields: [{ key: 'presentAddress', kind: 'long', max: 500, label: 'pf.street' }, { key: 'presentArea' }, { key: 'presentDistrict' }, { key: 'presentPostCode', max: 50 }, { key: 'presentCountry' }] },
  { title: 'permanentAddress', fields: [{ key: 'permanentAddress', kind: 'long', max: 500, label: 'pf.street' }, { key: 'permanentArea' }, { key: 'permanentDistrict' }, { key: 'permanentPostCode', max: 50 }, { key: 'permanentCountry' }] },
];

type ListKey = 'emergencyContacts' | 'family' | 'papers' | 'education' | 'earlierJobs' | 'languages';

export const personLists: Record<ListKey, Column[]> = {
  emergencyContacts: [{ key: 'name', required: true }, { key: 'relation' }, { key: 'phone', kind: 'tel', required: true, max: 50 }],
  family: [
    { key: 'relation', kind: 'choice', options: relations, prefix: 'pf.relation.', required: true }, { key: 'name', required: true }, { key: 'bornOn', kind: 'date' }, { key: 'gender', kind: 'choice', options: genders },
    { key: 'nationalId', max: 50 }, { key: 'phone', kind: 'tel', max: 50 }, { key: 'occupation' }, { key: 'nomineePercent', kind: 'number' }, { key: 'isDependant', kind: 'check' }],
  papers: [
    { key: 'kind', kind: 'choice', options: papers, prefix: 'pf.paper.', required: true }, { key: 'number', required: true, max: 50 }, { key: 'country' }, { key: 'issuedBy' }, { key: 'issuedAt' }, { key: 'issuedOn', kind: 'date' }, { key: 'expiresOn', kind: 'date' }],
  education: [
    { key: 'level', kind: 'choice', options: levels, prefix: 'pf.level.', required: true }, { key: 'degree', required: true }, { key: 'institute', required: true }, { key: 'subject', label: 'pf.subject' }, { key: 'result' }, { key: 'year', kind: 'number' }, { key: 'country' }],
  earlierJobs: [{ key: 'employer', required: true }, { key: 'position', required: true }, { key: 'from', kind: 'date' }, { key: 'until', kind: 'date', label: 'to' }, { key: 'place' }, { key: 'whyLeft' }],
  languages: [
    { key: 'name', required: true, label: 'pf.language' }, ...(['speaking', 'reading', 'writing'] as const).map((key): Column => ({ key, kind: 'choice', options: fluency, prefix: 'pf.fluency.', required: true }))],
};
const listKeys = Object.keys(personLists) as ListKey[];
const singles = groups.flatMap((g) => g.fields);
export const personFieldNames: string[] = [...singles.map((f) => f.key), ...listKeys];

export const usePersonForm = () => useApi<PersonForm>('/person-form');
const useOf = (form: PersonForm | undefined, key: string): FieldUse => form?.[key] ?? 'Optional';

export const emptyPerson = { fullName: '', emergencyContacts: [], family: [], papers: [], education: [], earlierJobs: [], languages: [] } as unknown as Personal;

/** What stands in the form, as the server wants it. */
export const readPerson = (form: FormData, lists: PersonLists) => ({ ...Object.fromEntries(singles.map((f) => [f.key, form.get(f.key) || null])), ...lists });

export type PersonLists = Pick<Personal, ListKey>;
export const listsOf = (p: Personal): PersonLists => Object.fromEntries(listKeys.map((k) => [k, p[k] ?? []])) as unknown as PersonLists;

/** How one value or one list reads. */
export function useShowPerson() {
  const { t, label, date, n } = useI18n();
  const one = (c: Column, value: unknown): string => value === null || value === undefined || value === '' ? ''
    : c.kind === 'date' ? date(String(value)) : c.kind === 'choice' ? label(`${c.prefix ?? ''}${value}`, String(value)) : c.kind === 'check' ? (value ? t(c.key as 'isDependant') : '')
      : c.key === 'nomineePercent' ? (value ? `${t('nomineePercent')} ${n(Number(value))}%` : '') : c.key === 'expiresOn' ? date(String(value)) : String(value);
  const row = (list: string, value: Row) => personLists[list as ListKey].map((c) => { const text = one(c, value[c.key]); return text && c.key === 'expiresOn' ? t('until', { date: text }) : text; }).filter(Boolean).join(' · ');
  return (key: string, value: unknown): string => key in personLists ? ((value ?? []) as Row[]).map((x) => row(key, x)).join('; ')
    : one(singles.find((f) => f.key === key) ?? { key }, value);
}

/** Everything about a person to read, group by group. What the company does not ask for is left out. */
export function PersonView({ person: p }: { person: Personal }) {
  const { t } = useI18n();
  const form = usePersonForm();
  const show = useShowPerson();
  return (
    <>
      {groups.map((g) => ({ ...g, fields: g.fields.filter((f) => useOf(form.data, f.key) !== 'Hidden') })).filter((g) => g.fields.length > 0).map((g) => (
        <section key={g.title} className="group"><h3>{t(g.title)}</h3><Facts items={g.fields.map((f) => [t((f.label ?? f.key) as 'fullName'), show(f.key, p[f.key])])} /></section>
      ))}
      {listKeys.filter((k) => useOf(form.data, k) !== 'Hidden').map((k) => (
        <section key={k} className="group"><h3>{t(k)}</h3>
          {(p[k] ?? []).length === 0 ? '–' : <ul className="requests">{(p[k] as unknown as Row[]).map((row, i) => <li key={i}><span>{show(k, [row])}</span></li>)}</ul>}
        </section>
      ))}
    </>
  );
}

/** The inputs for the same. The single values are read from the form, and the lists are kept by the caller. */
export function PersonInputs({ start, lists, onLists, without = [] }: { start: Personal; lists: PersonLists; onLists: (lists: PersonLists) => void; without?: string[] }) {
  const { t, label } = useI18n();
  const form = usePersonForm();
  const [same, setSame] = useState(false);
  const shows = (key: string) => !without.includes(key) && useOf(form.data, key) !== 'Hidden';
  const copy = (event: React.MouseEvent<HTMLButtonElement>) => {
    const inputs = event.currentTarget.form!;
    for (const part of ['Address', 'Area', 'District', 'PostCode', 'Country']) {
      const [from, to] = ['present', 'permanent'].map((x) => inputs.elements.namedItem(x + part) as HTMLInputElement | null);
      if (from && to) to.value = from.value;
    }
    setSame(true);
  };
  return (
    <>
      {groups.map((g) => ({ ...g, fields: g.fields.filter((f) => shows(f.key)) })).filter((g) => g.fields.length > 0).map((g) => (
        <fieldset key={g.title} className="wide group">
          <legend>{t(g.title)}</legend>
          {g.title === 'permanentAddress' && shows('presentAddress') && <button type="button" className="link" onClick={copy}>{t(same ? 'pf.copied' : 'pf.sameAddress')}</button>}
          <div className="form">
            {g.fields.map((f) => {
              const needed = f.required || useOf(form.data, f.key) === 'Required';
              return (
                <Field key={f.key} label={t((f.label ?? f.key) as 'fullName') + (needed ? ' *' : '')}>
                  <Input column={{ ...f, required: needed }} name={f.key} start={(start[f.key] as string | null) ?? ''} label={label} />
                </Field>
              );
            })}
          </div>
        </fieldset>
      ))}
      {listKeys.filter(shows).map((k) => (
        <Rows key={k} title={t(k) + (useOf(form.data, k) === 'Required' ? ' *' : '')} columns={personLists[k]} rows={lists[k] as unknown as Row[]} most={k === 'emergencyContacts' ? 5 : 20}
          onChange={(rows) => onLists({ ...lists, [k]: rows as unknown as EmergencyContact[] })} />
      ))}
      <datalist id="titles">{['Mr', 'Ms', 'Mrs', 'Dr', 'Prof', 'Engr', 'Md', 'জনাব', 'বেগম', 'ড.'].map((x) => <option key={x} value={x} />)}</datalist>
      <datalist id="blood">{['A+', 'A-', 'B+', 'B-', 'AB+', 'AB-', 'O+', 'O-'].map((x) => <option key={x} value={x} />)}</datalist>
    </>
  );
}

function Input({ column: c, name, start, label }: { column: Column; name: string; start: string; label: (key: string, other: string) => string }) {
  const shared = { name, required: c.required, defaultValue: start, maxLength: c.max ?? 200 };
  if (c.kind === 'long') return <textarea {...shared} />;
  if (c.kind === 'choice') return <select name={name} required={c.required} defaultValue={start}><option value="">–</option>{c.options!.map((o) => <option key={o} value={o}>{label(`${c.prefix ?? ''}${o}`, o)}</option>)}</select>;
  return <input {...shared} type={c.kind ?? 'text'} lang={name === 'fullNameBn' ? 'bn' : undefined} list={name === 'title' ? 'titles' : name === 'bloodGroup' ? 'blood' : undefined} />;
}

/** A list whose entries each have the same few fields. */
export function Rows({ title, columns, rows, most = 20, onChange }: { title: string; columns: Column[]; rows: Row[]; most?: number; onChange: (rows: Row[]) => void }) {
  const { t, label } = useI18n();
  const set = (i: number, key: string, value: unknown) => onChange(rows.map((row, j) => (j === i ? { ...row, [key]: value } : row)));
  const empty = () => Object.fromEntries(columns.map((c) => [c.key, c.kind === 'check' ? false : null]));
  return (
    <fieldset className="wide group">
      <legend>{title}</legend>
      {rows.map((row, i) => (
        <div key={i} className="entry">
          <div className="form">
            {columns.map((c) => c.kind === 'check' ? (
              <label key={c.key} className="check"><input type="checkbox" checked={!!row[c.key]} onChange={(e) => set(i, c.key, e.target.checked)} />{t(c.key as 'isDependant')}</label>
            ) : (
              <Field key={c.key} label={t((c.label ?? c.key) as 'name') + (c.required ? ' *' : '')}>
                {c.kind === 'choice' ? (
                  <select required={c.required} value={String(row[c.key] ?? '')} onChange={(e) => set(i, c.key, e.target.value || null)}><option value="">–</option>{c.options!.map((o) => <option key={o} value={o}>{label(`${c.prefix ?? ''}${o}`, o)}</option>)}</select>
                ) : (
                  <input type={c.kind ?? 'text'} required={c.required} maxLength={c.max ?? 200} min={c.kind === 'number' ? 0 : undefined} step="any" value={String(row[c.key] ?? '')}
                    onChange={(e) => set(i, c.key, e.target.value === '' ? null : c.kind === 'number' ? Number(e.target.value) : e.target.value)} />
                )}
              </Field>
            ))}
          </div>
          <button type="button" className="link" onClick={() => onChange(rows.filter((_, j) => j !== i))}>{t('remove')}</button>
        </div>
      ))}
      {rows.length < most && <button type="button" onClick={() => onChange([...rows, empty()])}>{t('add')}</button>}
    </fieldset>
  );
}

/** The company says which of the fields it asks for. */
export function FieldUses({ uses, onChange }: { uses: PersonForm; onChange: (uses: PersonForm) => void }) {
  const { t } = useI18n();
  const all: { title: string; keys: { key: string; text: string }[] }[] = [
    ...groups.map((g) => ({ title: t(g.title), keys: g.fields.filter((f) => f.key !== 'fullName').map((f) => ({ key: f.key as string, text: t((f.label ?? f.key) as 'fullName') })) })),
    { title: t('pf.lists'), keys: listKeys.map((k) => ({ key: k, text: t(k) })) },
  ];
  return (
    <>{all.map((g) => (
      <Card key={g.title} title={g.title}>
        <div className="form">{g.keys.map(({ key, text }) => (
          <Field key={key} label={text}>
            <select value={uses[key]} onChange={(e) => onChange({ ...uses, [key]: e.target.value as FieldUse })}>{(['Optional', 'Required', 'Hidden'] as const).map((x) => <option key={x} value={x}>{t(`pf.use.${x}`)}</option>)}</select>
          </Field>
        ))}</div>
      </Card>
    ))}</>
  );
}
