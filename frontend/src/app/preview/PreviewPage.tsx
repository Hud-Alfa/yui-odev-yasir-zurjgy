import { Route, Routes } from 'react-router'
import { NotFoundPage } from '../ErrorPage'
import { PreviewAuth } from './PreviewAuth'
import { PreviewGallery } from './PreviewGallery'
import { PreviewShell } from './PreviewShell'

/** Yalnızca geliştirmede açılır, API çağırmaz. */
export function Component() {
  return (
    <Routes>
      <Route index element={<PreviewGallery />} />
      <Route element={<PreviewAuth />}>
        <Route path="login" element={null} />
        <Route path="register" element={null} />
      </Route>
      <Route path="shell" element={<PreviewShell />} />
      <Route path="*" element={<NotFoundPage />} />
    </Routes>
  )
}
