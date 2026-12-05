import Layout from '../Layout'

export default function Home() {
  return (
    <Layout>
      <h1 data-testid="home-title">Home</h1>
      <p>This page was rendered on the server by QuickJS, inside the .NET process.</p>
    </Layout>
  )
}
