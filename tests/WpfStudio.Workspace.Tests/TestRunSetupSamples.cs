namespace WpfStudio.Workspace.Tests;

/// <summary>
/// Results files written by real runs of the same parameterized tests (xUnit 2.9 and NUnit 4.6 and MSTest 4.5 through dotnet test, and
/// MSTest 4.5 and xUnit.net v3 4.0 as Microsoft.Testing.Platform applications), cut down to a few cases each and without their machine paths.
/// </summary>
internal static class TestRunSetupSamples
{
    public const string XunitTwo = """
        <?xml version="1.0" encoding="utf-8"?>
        <TestRun xmlns="http://microsoft.com/schemas/VisualStudio/TeamTest/2010">
          <Results>
            <UnitTestResult testId="c913865c-5d31-3e19-e501-87cdc969edc1" testName="Shop.Cart.Many(n: 1)" duration="00:00:00.0002763" outcome="Passed" />
            <UnitTestResult testId="00c6c280-e7b6-1acb-8b9c-57353a02ebeb" testName="Shop.Cart.Odd(s: &quot;x(y)&quot;)" duration="00:00:00.0000009" outcome="Passed" />
            <UnitTestResult testId="b9297a14-2d30-6443-d250-d2643f5e0b44" testName="Shop.Cart.Odd(s: &quot;a,b&quot;)" duration="00:00:00.0000008" outcome="Passed" />
            <UnitTestResult testId="a77b6269-20a1-5d2e-2907-00379dbd56e6" testName="Shop.Cart.Many(n: 2)" duration="00:00:00.0082451" outcome="Failed"><Output><ErrorInfo><Message>Assert.Equal() Failure: Values differ</Message></ErrorInfo></Output></UnitTestResult>
          </Results>
          <TestDefinitions>
            <UnitTest name="Shop.Cart.Odd(s: &quot;a,b&quot;)" id="b9297a14-2d30-6443-d250-d2643f5e0b44"><TestMethod adapterTypeName="executor://xunit/VsTestRunner3/netcore/" className="Shop.Cart" name="Odd" /></UnitTest>
            <UnitTest name="Shop.Cart.Many(n: 1)" id="c913865c-5d31-3e19-e501-87cdc969edc1"><TestMethod adapterTypeName="executor://xunit/VsTestRunner3/netcore/" className="Shop.Cart" name="Many" /></UnitTest>
            <UnitTest name="Shop.Cart.Odd(s: &quot;x(y)&quot;)" id="00c6c280-e7b6-1acb-8b9c-57353a02ebeb"><TestMethod adapterTypeName="executor://xunit/VsTestRunner3/netcore/" className="Shop.Cart" name="Odd" /></UnitTest>
            <UnitTest name="Shop.Cart.Many(n: 2)" id="a77b6269-20a1-5d2e-2907-00379dbd56e6"><TestMethod adapterTypeName="executor://xunit/VsTestRunner3/netcore/" className="Shop.Cart" name="Many" /></UnitTest>
          </TestDefinitions>
        </TestRun>
        """;

    public const string NUnit = """
        <?xml version="1.0" encoding="utf-8"?>
        <TestRun xmlns="http://microsoft.com/schemas/VisualStudio/TeamTest/2010">
          <Results>
            <UnitTestResult testId="7cee37a3-51b0-4cd6-ed46-0198a1b96d46" testName="Many(2)" duration="00:00:00.0228480" outcome="Failed"><Output><ErrorInfo><Message>Assert.That(n, Is.EqualTo(1))</Message></ErrorInfo></Output></UnitTestResult>
            <UnitTestResult testId="76fc8b74-2ab6-d943-22ab-46ffda833642" testName="Many(1)" duration="00:00:00.0033130" outcome="Passed" />
            <UnitTestResult testId="c5e9d5a2-2cee-981d-ad21-085612775cdf" testName="Odd(&quot;a,b&quot;)" duration="00:00:00.0016530" outcome="Passed" />
            <UnitTestResult testId="b8647d97-f789-70fc-19bb-c1d1d12eb696" testName="Odd(&quot;x(y)&quot;)" duration="00:00:00.0001870" outcome="Passed" />
          </Results>
          <TestDefinitions>
            <UnitTest name="Odd(&quot;x(y)&quot;)" id="b8647d97-f789-70fc-19bb-c1d1d12eb696"><TestMethod adapterTypeName="executor://nunit3testexecutor/" className="Shop.Cart" name="Odd(&quot;x(y)&quot;)" /></UnitTest>
            <UnitTest name="Odd(&quot;a,b&quot;)" id="c5e9d5a2-2cee-981d-ad21-085612775cdf"><TestMethod adapterTypeName="executor://nunit3testexecutor/" className="Shop.Cart" name="Odd(&quot;a,b&quot;)" /></UnitTest>
            <UnitTest name="Many(1)" id="76fc8b74-2ab6-d943-22ab-46ffda833642"><TestMethod adapterTypeName="executor://nunit3testexecutor/" className="Shop.Cart" name="Many(1)" /></UnitTest>
            <UnitTest name="Many(2)" id="7cee37a3-51b0-4cd6-ed46-0198a1b96d46"><TestMethod adapterTypeName="executor://nunit3testexecutor/" className="Shop.Cart" name="Many(2)" /></UnitTest>
          </TestDefinitions>
        </TestRun>
        """;

    public const string MSTest = """
        <?xml version="1.0" encoding="utf-8"?>
        <TestRun xmlns="http://microsoft.com/schemas/VisualStudio/TeamTest/2010">
          <Results>
            <UnitTestResult testId="1991ee66-2789-8740-b293-9adfd5525609" testName="Odd (&quot;x(y)&quot;)" duration="00:00:00.0001969" outcome="Passed" />
            <UnitTestResult testId="18504567-50f1-823c-bcae-a798d7cd1344" testName="Odd (&quot;a,b&quot;)" duration="00:00:00.0001103" outcome="Passed" />
            <UnitTestResult testId="1c7ec3f8-cd51-8660-a2e4-03df74352850" testName="Many (2)" duration="00:00:00.0083325" outcome="Failed"><Output><ErrorInfo><Message>Assertion failed. Expected values to be equal.</Message></ErrorInfo></Output></UnitTestResult>
            <UnitTestResult testId="1c63a57f-5d3d-8c35-b3a9-032a3ae20f35" testName="Many (1)" duration="00:00:00.0073969" outcome="Passed" />
          </Results>
          <TestDefinitions>
            <UnitTest name="Many (1)" id="1c63a57f-5d3d-8c35-b3a9-032a3ae20f35"><TestMethod adapterTypeName="executor://mstestadapter/v4" className="Shop.Cart" name="Many" /></UnitTest>
            <UnitTest name="Odd (&quot;x(y)&quot;)" id="1991ee66-2789-8740-b293-9adfd5525609"><TestMethod adapterTypeName="executor://mstestadapter/v4" className="Shop.Cart" name="Odd" /></UnitTest>
            <UnitTest name="Odd (&quot;a,b&quot;)" id="18504567-50f1-823c-bcae-a798d7cd1344"><TestMethod adapterTypeName="executor://mstestadapter/v4" className="Shop.Cart" name="Odd" /></UnitTest>
            <UnitTest name="Many (2)" id="1c7ec3f8-cd51-8660-a2e4-03df74352850"><TestMethod adapterTypeName="executor://mstestadapter/v4" className="Shop.Cart" name="Many" /></UnitTest>
          </TestDefinitions>
        </TestRun>
        """;

    public const string MSTestRunner = """
        <?xml version="1.0" encoding="utf-8"?>
        <TestRun xmlns="http://microsoft.com/schemas/VisualStudio/TeamTest/2010">
          <Results>
            <UnitTestResult testId="19f9c145-dcaf-8d35-a59f-29164d75d401" testName="Many (1)" duration="00:00:00.0067994" outcome="Passed" />
            <UnitTestResult testId="113689d1-64e6-8b00-ac31-e02f645f997e" testName="Many (2)" duration="00:00:00.0127140" outcome="Failed"><Output><ErrorInfo><Message>Assertion failed. Expected values to be equal.</Message></ErrorInfo></Output></UnitTestResult>
            <UnitTestResult testId="157f5dcb-b9c1-8906-9e8c-cae1c36f222b" testName="Odd (&quot;a,b&quot;)" duration="00:00:00.0000958" outcome="Passed" />
            <UnitTestResult testId="16a9d13e-8f03-893e-9112-5220914ca0e2" testName="Odd (&quot;x(y)&quot;)" duration="00:00:00.0003191" outcome="Passed" />
          </Results>
          <TestDefinitions>
            <UnitTest name="Many (1)" id="19f9c145-dcaf-8d35-a59f-29164d75d401"><TestMethod adapterTypeName="executor://MSTestExtension/4.5.3" className="Runner.Cart" name="Many" /></UnitTest>
            <UnitTest name="Many (2)" id="113689d1-64e6-8b00-ac31-e02f645f997e"><TestMethod adapterTypeName="executor://MSTestExtension/4.5.3" className="Runner.Cart" name="Many" /></UnitTest>
            <UnitTest name="Odd (&quot;a,b&quot;)" id="157f5dcb-b9c1-8906-9e8c-cae1c36f222b"><TestMethod adapterTypeName="executor://MSTestExtension/4.5.3" className="Runner.Cart" name="Odd" /></UnitTest>
            <UnitTest name="Odd (&quot;x(y)&quot;)" id="16a9d13e-8f03-893e-9112-5220914ca0e2"><TestMethod adapterTypeName="executor://MSTestExtension/4.5.3" className="Runner.Cart" name="Odd" /></UnitTest>
          </TestDefinitions>
        </TestRun>
        """;

    public const string XunitThree = """
        <?xml version="1.0" encoding="utf-8"?>
        <TestRun xmlns="http://microsoft.com/schemas/VisualStudio/TeamTest/2010">
          <Results>
            <UnitTestResult testId="0d0f3fa7-1fc9-48fd-b202-bf88e9fa7654" testName="Three.Cart.Odd(s: &quot;x(y)&quot;)" duration="00:00:00.0000000" outcome="Passed" />
            <UnitTestResult testId="b353c4c5-79eb-4914-8627-02589b4fdebb" testName="Three.Cart.Odd(s: &quot;a,b&quot;)" duration="00:00:00.0000000" outcome="Passed" />
            <UnitTestResult testId="35ca9d6d-a7db-4213-90a4-d59e0b70f9f4" testName="Three.Cart.Many(n: 1)" duration="00:00:00.0030000" outcome="Passed" />
            <UnitTestResult testId="22d7b9b9-eb33-4cb6-a314-4835148c107d" testName="Three.Cart.Many(n: 2)" duration="00:00:00.0020000" outcome="Failed"><Output><ErrorInfo><Message>Assert.Equal() Failure: Values differ</Message></ErrorInfo></Output></UnitTestResult>
          </Results>
          <TestDefinitions>
            <UnitTest name="Three.Cart.Odd(s: &quot;x(y)&quot;)" id="0d0f3fa7-1fc9-48fd-b202-bf88e9fa7654"><TestMethod adapterTypeName="executor://f323cba7-1175-4685-a724-63cf0ae3504f/xunit.v3/4.0.4" className="Three.Cart" name="Odd" /></UnitTest>
            <UnitTest name="Three.Cart.Odd(s: &quot;a,b&quot;)" id="b353c4c5-79eb-4914-8627-02589b4fdebb"><TestMethod adapterTypeName="executor://f323cba7-1175-4685-a724-63cf0ae3504f/xunit.v3/4.0.4" className="Three.Cart" name="Odd" /></UnitTest>
            <UnitTest name="Three.Cart.Many(n: 1)" id="35ca9d6d-a7db-4213-90a4-d59e0b70f9f4"><TestMethod adapterTypeName="executor://f323cba7-1175-4685-a724-63cf0ae3504f/xunit.v3/4.0.4" className="Three.Cart" name="Many" /></UnitTest>
            <UnitTest name="Three.Cart.Many(n: 2)" id="22d7b9b9-eb33-4cb6-a314-4835148c107d"><TestMethod adapterTypeName="executor://f323cba7-1175-4685-a724-63cf0ae3504f/xunit.v3/4.0.4" className="Three.Cart" name="Many" /></UnitTest>
          </TestDefinitions>
        </TestRun>
        """;
}
