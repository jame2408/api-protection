<template>
  <div class="space-y-1 text-sm text-neutral-700">
    <p>每個請求依 RFC 9421 以私鑰簽章（ecdsa-p256-sha256）：</p>
    <ul class="list-disc pl-5">
      <li>簽入方法、主機、路徑、query；有內容時再簽內容類型與 Content-Digest。</li>
      <li>參數 <code>keyid</code> 填金鑰 ID，<code>tag</code> 固定為 <code>apikeymgmt-v1</code>，每次用新的 <code>nonce</code>。</li>
      <li>用戶端時鐘需準確；重試要重新簽章。</li>
    </ul>
    <p>
      <a
        href="https://github.com/jame2408/api-protection/tree/main/samples/request-signing"
        target="_blank"
        rel="noopener noreferrer"
        class="underline"
      >C# 與 Node 簽章範例（samples/request-signing）</a>
    </p>
  </div>
</template>
