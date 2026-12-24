<script setup lang="ts">
import { can, type Permission } from '~~/shared/utils/roles'

const { user, logout } = useAuth()
const { restore } = useTenant()

onMounted(restore)

const links: { to: string, label: string, permission?: Permission }[] = [
  { to: '/', label: '總覽' },
  { to: '/tenants', label: '租戶', permission: 'manageTenants' },
  { to: '/consumers', label: 'Consumer', permission: 'viewConsumers' },
  { to: '/keys', label: '金鑰' },
  { to: '/teams', label: '團隊', permission: 'viewTeams' },
  { to: '/access-grants', label: '存取授權', permission: 'viewTeams' },
  { to: '/scopes', label: 'Scope', permission: 'viewScopes' },
  { to: '/alerts', label: '警報', permission: 'viewAlerts' },
  { to: '/rules', label: '偵測規則', permission: 'manageRules' },
  { to: '/audit', label: '稽核', permission: 'viewAudit' },
  { to: '/security-events', label: '安全事件', permission: 'viewSecurityEvents' },
  { to: '/security-alerts', label: '安全告警', permission: 'viewSecurityAlerts' },
  { to: '/settings', label: '平台設定', permission: 'viewSettings' },
]

const visible = computed(() => links.filter(l => !l.permission || can(user.value?.role, l.permission)))

const copied = ref('')
async function copySubject() {
  try {
    await navigator.clipboard.writeText(user.value?.sub ?? '')
    copied.value = '已複製。'
  }
  catch {
    copied.value = '無法自動複製，請手動選取。'
  }
}
</script>

<template>
  <div class="min-h-dvh bg-neutral-50 text-neutral-900">
    <header class="border-b border-neutral-200 bg-white">
      <div class="mx-auto flex max-w-6xl flex-wrap items-center justify-between gap-2 px-4 py-3">
        <p class="font-semibold">
          API 金鑰管理
        </p>
        <div
          v-if="user"
          class="flex flex-wrap items-center gap-2 text-sm"
        >
          <span class="break-all">{{ user.name }}</span>
          <UBadge
            color="neutral"
            variant="subtle"
            data-testid="session-role"
          >
            {{ ROLE_NAMES[user.role] }}
          </UBadge>
          <span class="text-neutral-600">登入到 {{ formatTime(new Date(user.exp * 1000).toISOString()) }}</span>
          <UButton
            color="neutral"
            variant="outline"
            size="sm"
            icon="i-lucide-log-out"
            @click="logout"
          >
            登出
          </UButton>
        </div>
      </div>
      <div
        v-if="user"
        class="mx-auto flex max-w-6xl flex-wrap items-center gap-2 px-4 pb-2 text-xs text-neutral-600"
      >
        <span>我的識別碼</span>
        <code
          class="min-w-0 select-all break-all font-mono"
          data-testid="session-sub"
        >{{ user.sub }}</code>
        <UButton
          color="neutral"
          variant="ghost"
          size="xs"
          icon="i-lucide-copy"
          aria-label="複製我的識別碼"
          @click="copySubject"
        />
        <span role="status">{{ copied }}</span>
      </div>
      <nav
        aria-label="主選單"
        class="mx-auto flex max-w-6xl flex-wrap gap-1 px-4 pb-2"
      >
        <NuxtLink
          v-for="link in visible"
          :key="link.to"
          :to="link.to"
          class="rounded-md px-3 py-1.5 text-sm text-neutral-700 hover:bg-neutral-100"
          active-class="bg-neutral-900 text-white hover:bg-neutral-900"
        >
          {{ link.label }}
        </NuxtLink>
      </nav>
    </header>
    <main class="mx-auto max-w-6xl space-y-4 px-4 py-6">
      <slot />
    </main>
  </div>
</template>
