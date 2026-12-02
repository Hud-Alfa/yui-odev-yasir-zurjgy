// Modüllerden önce çalışır, onları import edemez. Kuralı src/storage/theme.ts ile aynı olmalı.
;(() => {
  let theme = null
  try {
    theme = localStorage.getItem('paysync.theme')
  } catch {
    // Depolama kapalı olabilir.
  }
  if (theme !== 'light' && theme !== 'dark') {
    theme = matchMedia('(prefers-color-scheme: dark)').matches ? 'dark' : 'light'
  }
  document.documentElement.dataset.theme = theme
  // Stil dosyası gelene kadar boş sayfanın rengini belirler.
  document.documentElement.style.colorScheme = theme
})()
