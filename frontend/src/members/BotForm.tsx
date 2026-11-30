import { useState, type FormEvent } from 'react'
import { fieldErrors, formLevelError, ProblemError } from '../api/problem.ts'
import { FormError } from '../components/FormError.tsx'
import { FormField } from '../components/FormField.tsx'
import { SelectField } from '../components/SelectField.tsx'
import { Button } from '../components/ui/Button.tsx'
import { messages } from '../i18n/messages.ts'
import { useCreateBot, type BotRole, type CreatedBot } from './useBots.ts'

const FIELDS = ['displayName', 'role']
const text = messages.bots

function roleOptions(addAdmins: boolean): { value: BotRole; label: string }[] {
  const roles: BotRole[] = addAdmins ? ['admin', 'member', 'viewer'] : ['member', 'viewer']
  return roles.map((role) => ({ value: role, label: messages.roles[role] ?? role }))
}

/** "Add a bot" (TREK-49): a name and a role, Member by default. Only an Owner is offered Admin; no bot is an Owner. */
export function BotForm({ addAdmins, onCreated }: { addAdmins: boolean; onCreated: (created: CreatedBot) => void }) {
  const createBot = useCreateBot()
  const [displayName, setDisplayName] = useState('')
  const [role, setRole] = useState<BotRole>('member')

  function onSubmit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    createBot.mutate(
      { displayName, role },
      {
        onSuccess: (created) => {
          setDisplayName('')
          setRole('member')
          onCreated(created)
          // The page shows the secret now; the mutation keeps no copy of it.
          createBot.reset()
        },
      },
    )
  }

  const problem = createBot.error instanceof ProblemError ? createBot.error.problem : null
  const errors = problem ? fieldErrors(problem) : {}
  const formError = createBot.error ? (problem ? formLevelError(problem, FIELDS) : messages.common.unexpectedError) : null

  return (
    <form aria-labelledby="bot-form-title" className="grid gap-4 rounded-xl border border-border bg-surface p-4" onSubmit={onSubmit} noValidate>
      <h2 id="bot-form-title" className="text-lg font-semibold">
        {text.formTitle}
      </h2>
      <p className="text-sm text-muted-foreground">{text.intro}</p>
      <FormError message={formError} />
      <div className="grid gap-4 sm:grid-cols-[1fr_12rem]">
        <FormField
          label={text.name}
          name="displayName"
          autoComplete="off"
          required
          maxLength={80}
          value={displayName}
          onChange={(event) => setDisplayName(event.target.value)}
          error={errors.displayName}
        />
        <SelectField
          label={text.role}
          name="role"
          value={role}
          options={roleOptions(addAdmins)}
          onChange={(event) => setRole(event.target.value as BotRole)}
          error={errors.role}
        />
      </div>
      <div className="flex justify-end">
        <Button type="submit" disabled={createBot.isPending}>
          {createBot.isPending ? text.submitting : text.submit}
        </Button>
      </div>
    </form>
  )
}
