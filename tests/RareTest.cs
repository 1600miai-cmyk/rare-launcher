// Stand-in app for the tests: does nothing and closes by itself.
static class RareTest {
    static void Main() { System.Threading.Thread.Sleep(System.TimeSpan.FromSeconds(60)); }
}
