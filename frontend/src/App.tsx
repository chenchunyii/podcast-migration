import { Link, Route, Routes } from 'react-router'
import { EpisodeListPage } from './pages/EpisodeListPage'
import { EpisodePage } from './pages/EpisodePage'

export default function App() {
  return (
    <>
      <header className="site-header">
        <Link to="/">Podcast 逐字稿</Link>
      </header>
      <main>
        <Routes>
          <Route path="/" element={<EpisodeListPage />} />
          <Route path="/episode/:id" element={<EpisodePage />} />
          <Route path="*" element={<p className="muted">找不到這個頁面。</p>} />
        </Routes>
      </main>
    </>
  )
}
