import { NavLink, Outlet, ScrollRestoration } from 'react-router'

export function RootLayout() {
  return (
    <div className="app">
      <a href="#main" className="skip-link">
        Skip to content
      </a>
      <header className="app-header">
        <div className="container app-header__inner">
          <NavLink to="/" className="brand" end>
            <span aria-hidden="true">🕸️</span> Web Crawler
          </NavLink>
          <nav aria-label="Main">
            <ul className="nav">
              <li>
                <NavLink to="/" end className="nav__link">
                  Start Crawl
                </NavLink>
              </li>
              <li>
                <NavLink to="/history" className="nav__link">
                  History
                </NavLink>
              </li>
            </ul>
          </nav>
        </div>
      </header>
      <main id="main" className="container app-main" tabIndex={-1}>
        <Outlet />
      </main>
      <ScrollRestoration />
    </div>
  )
}
