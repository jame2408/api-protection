<script setup lang="ts">
import type { AccessGrant, Team, TeamScope } from '~/utils/models'
import { checkJustification, checkScopes } from '~~/shared/utils/validation'

const props = defineProps<{ teams: Team[] }>()
const emit = defineEmits<{ close: [], created: [grant: AccessGrant] }>()

const { path } = useTenant()
const api = useApi()
const form = useSubmit()

const mine = computed(() => props.teams.filter(t => t.isAdmin))
const draft = reactive({
  consumerTeamId: mine.value.length === 1 ? mine.value[0]!.teamId : '',
  providerTeamId: '',
  scopes: [] as string[],
  justification: '',
})
const toItems = (list: Team[]) => list.map(t => ({ label: t.name, value: t.teamId }))

const offered = useResource(async () => (draft.providerTeamId
  ? approvedNames((await api<{ data: TeamScope[] }>(path(`/teams/${encodeURIComponent(draft.providerTeamId)}/scopes`))).data)
  : []))

watch(() => draft.providerTeamId, () => {
  draft.scopes = []
  offered.reload()
})
watch(() => draft.consumerTeamId, (id) => {
  if (draft.providerTeamId === id) draft.providerTeamId = ''
})

async function save() {
  const check = (draft.consumerTeamId ? null : '請選擇使用方團隊。')
    ?? (draft.providerTeamId ? null : '請選擇提供方團隊。')
    ?? checkScopes(draft.scopes)
    ?? checkJustification(draft.justification)

  let grant: AccessGrant | undefined
  const done = await form.submit(check, async () => {
    grant = await api<AccessGrant>(path(`/teams/${encodeURIComponent(draft.consumerTeamId)}/access-requests`), {
      method: 'POST',
      body: {
        providerTeamId: draft.providerTeamId,
        scopes: draft.scopes,
        justification: draft.justification.trim(),
      },
    })
  })
  if (done && grant) emit('created', grant)
}
</script>

<template>
  <FormModal
    :open="true"
    title="申請存取"
    description="向提供方團隊申請使用它的 scope，由對方的管理者審核。"
    confirm-label="送出申請"
    :pending="form.pending.value"
    :invalid="form.invalid.value"
    :error="form.error.value"
    @update:open="emit('close')"
    @submit="save"
    @refresh="emit('close')"
  >
    <UFormField
      label="使用方團隊"
      required
      help="只列出你管理的團隊。"
    >
      <USelect
        v-model="draft.consumerTeamId"
        :items="toItems(mine)"
        placeholder="選擇團隊"
        class="w-full"
      />
    </UFormField>
    <UFormField
      label="提供方團隊"
      required
    >
      <USelect
        v-model="draft.providerTeamId"
        :items="toItems(teams.filter(t => t.teamId !== draft.consumerTeamId))"
        placeholder="選擇團隊"
        class="w-full"
      />
    </UFormField>
    <fieldset
      v-if="draft.providerTeamId"
      class="space-y-2"
    >
      <legend class="text-sm font-medium">
        scope（至少一個）
      </legend>
      <ListState
        :loading="offered.loading.value"
        :error="offered.error.value"
        :empty="(offered.data.value?.length ?? 0) === 0"
        empty-text="這個團隊沒有可申請的 scope。"
        @retry="offered.reload()"
      >
        <ScopeChecklist
          v-model="draft.scopes"
          :options="offered.data.value!"
        />
      </ListState>
    </fieldset>
    <UFormField
      label="申請理由"
      required
      help="最多 1000 字元。"
    >
      <UTextarea
        v-model="draft.justification"
        class="w-full"
        :maxlength="1000"
      />
    </UFormField>
  </FormModal>
</template>
