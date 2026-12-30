import { useState } from 'react';
import { Link } from 'react-router-dom';
import { api, useApi, type Me, type TaskOwner, type TaskRow, type TaskTemplate } from '../api';
import { useI18n } from '../i18n';
import { Card, ErrorNote, Field, FormDialog, Loaded, Page, Tabs, today, useMessage, useSend, startTab } from '../ui';

const owners: TaskOwner[] = ['Hr', 'Manager', 'Employee'];
const kinds = ['Onboarding', 'Offboarding'] as const;

/** What this person has to do for people who join or leave. HR also keeps the lists that each of them starts with. */
export function Tasks({ me }: { me: Me }) {
  const { t } = useI18n();
  const [tab, setTab] = useState(startTab(['mine', 'lists'] as const));
  const tasks = useApi<TaskRow[]>('/tasks/mine');
  return (
    <Page title={t('tasks')} note={t('tasksNote')}>
      {me.roles.some((r) => r === 'HrAdmin' || r === 'HrHead') && <Tabs names={[['mine', t('myTasks')], ['lists', t('taskLists')]]} current={tab} onChange={setTab} />}
      {tab === 'mine' ? <Card><Loaded query={tasks}>{(rows) => <TaskList rows={rows} showName />}</Loaded></Card> : <Templates canEdit={me.roles.includes('HrAdmin')} />}
    </Page>
  );
}

function TaskList({ rows, showName = false }: { rows: TaskRow[]; showName?: boolean }) {
  const { t, date } = useI18n();
  const mark = useSend((task: TaskRow) => api.put(`/tasks/${task.id}`, { isDone: !task.doneAt }));
  if (rows.length === 0) return <p className="empty">{t('noTasks')}</p>;
  return (
    <>
      <ErrorNote error={mark.error} />
      <ul className="requests tasks">
        {rows.map((x) => (
          <li key={x.id}>
            <label><input type="checkbox" checked={!!x.doneAt} disabled={!x.canMark || mark.isPending} onChange={() => mark.mutate(x)} />{x.title}</label>
            {showName && <Link to={`/employees/${x.employmentId}?tab=tasks`}>{x.fullName}</Link>}
            <span>{t(`owner.${x.owner}`)}</span>
            <span className={`status ${x.doneAt ? 'good' : x.dueOn < today() ? 'bad' : ''}`}>{x.doneAt ? t('doneBy', { name: x.doneByName! }) : t('until', { date: date(x.dueOn) })}</span>
          </li>
        ))}
      </ul>
    </>
  );
}

/** The tab on an employee's page. */
export function EmployeeTasks({ id, canAdd }: { id: string; canAdd: boolean }) {
  const { t } = useI18n();
  const message = useMessage();
  const [adding, setAdding] = useState(false);
  const tasks = useApi<TaskRow[]>(`/employees/${id}/tasks`);
  const send = useSend((form: FormData) => api.post(`/employees/${id}/tasks`, Object.fromEntries(form)), () => { message(t('saved')); setAdding(false); });
  return (
    <Card title={t('tasks')} actions={canAdd && <button onClick={() => setAdding(true)}>{t('addTask')}</button>}>
      <Loaded query={tasks}>{(rows) => <TaskList rows={rows} />}</Loaded>
      {adding && (
        <FormDialog title={t('addTask')} submit={t('save')} onSubmit={(form) => send.mutate(form)} onClose={() => setAdding(false)} error={send.error} busy={send.isPending}>
          <div className="wide"><Field label={t('taskTitle')}><input name="title" required maxLength={200} /></Field></div>
          <Field label={t('whoDoesIt')}><select name="owner">{owners.map((o) => <option key={o} value={o}>{t(`owner.${o}`)}</option>)}</select></Field>
          <Field label={t('dueOn')}><input name="dueOn" type="date" required defaultValue={today()} /></Field>
        </FormDialog>
      )}
    </Card>
  );
}

function Templates({ canEdit }: { canEdit: boolean }) {
  const { t } = useI18n();
  const message = useMessage();
  const [editing, setEditing] = useState<Partial<TaskTemplate>>();
  const templates = useApi<TaskTemplate[]>('/task-templates');
  const send = useSend((form: FormData) => {
    const body = { ...Object.fromEntries(form), kind: editing!.kind, days: Number(form.get('days')), isActive: !form.has('isClosed') };
    return editing!.id ? api.put(`/task-templates/${editing!.id}`, body) : api.post('/task-templates', body);
  }, () => { message(t('saved')); setEditing(undefined); });
  const day = (x: number) => (x === 0 ? t('sameDay') : x < 0 ? t('daysBefore', { n: -x }) : t('daysAfter', { n: x }));
  return (
    <>
      <p className="hint">{t('templatesNote')}</p>
      {kinds.map((kind) => (
        <Card key={kind} title={t(`tasks.${kind}`)} actions={canEdit && <button onClick={() => setEditing({ kind })}>{t('addTask')}</button>}>
          <Loaded query={templates}>{(rows) => (
            <ul className="requests">
              {rows.filter((x) => x.kind === kind).map((x) => (
                <li key={x.id}>
                  {canEdit ? <button className="link" onClick={() => setEditing(x)}>{x.title}</button> : x.title}
                  <span lang="bn">{x.titleBn}</span><span>{t(`owner.${x.owner}`)} · {day(x.days)}</span>{!x.isActive && <span className="status">{t('Closed')}</span>}
                </li>
              ))}
            </ul>
          )}</Loaded>
        </Card>
      ))}
      {editing && (
        <FormDialog title={t(`tasks.${editing.kind!}`)} submit={t('save')} onSubmit={(form) => send.mutate(form)} onClose={() => setEditing(undefined)} error={send.error} busy={send.isPending}>
          <Field label={t('nameEn')}><input name="title" required maxLength={200} defaultValue={editing.title} /></Field>
          <Field label={t('nameBn')}><input name="titleBn" lang="bn" maxLength={200} defaultValue={editing.titleBn ?? ''} /></Field>
          <Field label={t('whoDoesIt')}><select name="owner" defaultValue={editing.owner}>{owners.map((o) => <option key={o} value={o}>{t(`owner.${o}`)}</option>)}</select></Field>
          <Field label={t('daysFrom')}><input name="days" type="number" min={-90} max={365} required defaultValue={editing.days ?? 0} /></Field>
          {editing.id && <label className="check"><input name="isClosed" type="checkbox" defaultChecked={!editing.isActive} />{t('notUsed')}</label>}
        </FormDialog>
      )}
    </>
  );
}
