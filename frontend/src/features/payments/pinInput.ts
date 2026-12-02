/** PIN alanı: gizli, sayısal klavye, tarayıcı saklamaz. */
export const pinInput = {
  type: 'password',
  inputMode: 'numeric',
  autoComplete: 'off',
  maxLength: 6,
  autoCapitalize: 'none',
  autoCorrect: 'off',
  spellCheck: false,
} as const
