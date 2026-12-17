namespace WpfStudio.Workspace.Tests.Coverage;

/// <summary>
/// Reports that coverlet.collector 6.0.4 and Microsoft.CodeCoverage 17.14.1 wrote for the same small library and test project on .NET 10, with
/// the folder they ran in replaced by C:\src\Shop. The library has a partial class in two files, a nested class, a generic class, an async
/// method, an iterator, a lambda and a local function.
/// </summary>
internal static class CoverageSamples
{
    public const string Coverlet = """
        <?xml version="1.0" encoding="utf-8"?>
        <coverage line-rate="0.9129999999999999" branch-rate="0.7" version="1.9" timestamp="1797488641" lines-covered="21" lines-valid="23" branches-covered="7" branches-valid="10">
          <sources>
            <source>C:\src\Shop\Lib\</source>
          </sources>
          <packages>
            <package name="Lib" line-rate="0.9129999999999999" branch-rate="0.7" complexity="17">
              <classes>
                <class name="Shop.Calc" filename="Calc.cs" line-rate="0.7142000000000001" branch-rate="0.25" complexity="6">
                  <methods>
                    <method name="Add" signature="(System.Int32,System.Int32)" line-rate="1" branch-rate="1" complexity="1">
                      <lines>
                        <line number="5" hits="1" branch="False" />
                      </lines>
                    </method>
                    <method name="Sign" signature="(System.Int32)" line-rate="0.8" branch-rate="0.25" complexity="4">
                      <lines>
                        <line number="8" hits="1" branch="False" />
                        <line number="9" hits="1" branch="True" condition-coverage="50% (1/2)">
                          <conditions>
                            <condition number="7" type="jump" coverage="50%" />
                          </conditions>
                        </line>
                        <line number="10" hits="1" branch="False" />
                        <line number="11" hits="0" branch="True" condition-coverage="0% (0/2)">
                          <conditions>
                            <condition number="15" type="jump" coverage="0%" />
                          </conditions>
                        </line>
                        <line number="12" hits="1" branch="False" />
                      </lines>
                    </method>
                    <method name="Never" signature="()" line-rate="0" branch-rate="1" complexity="1">
                      <lines>
                        <line number="26" hits="0" branch="False" />
                      </lines>
                    </method>
                  </methods>
                  <lines>
                    <line number="5" hits="1" branch="False" />
                    <line number="8" hits="1" branch="False" />
                    <line number="9" hits="1" branch="True" condition-coverage="50% (1/2)">
                      <conditions>
                        <condition number="7" type="jump" coverage="50%" />
                      </conditions>
                    </line>
                    <line number="10" hits="1" branch="False" />
                    <line number="11" hits="0" branch="True" condition-coverage="0% (0/2)">
                      <conditions>
                        <condition number="15" type="jump" coverage="0%" />
                      </conditions>
                    </line>
                    <line number="12" hits="1" branch="False" />
                    <line number="26" hits="0" branch="False" />
                  </lines>
                </class>
                <class name="Shop.Calc/Inner" filename="Calc.cs" line-rate="1" branch-rate="1" complexity="1">
                  <methods>
                    <method name="Value" signature="(System.Func`2&lt;System.Int32,System.Int32&gt;)" line-rate="1" branch-rate="1" complexity="1">
                      <lines>
                        <line number="30" hits="1" branch="False" />
                      </lines>
                    </method>
                  </methods>
                  <lines>
                    <line number="30" hits="1" branch="False" />
                  </lines>
                </class>
                <class name="Shop.Calc/&lt;TwiceAsync&gt;d__2" filename="Calc.cs" line-rate="1" branch-rate="1" complexity="2">
                  <methods>
                    <method name="MoveNext" signature="()" line-rate="1" branch-rate="1" complexity="2">
                      <lines>
                        <line number="15" hits="1" branch="False" />
                        <line number="16" hits="1" branch="True" condition-coverage="100% (2/2)">
                          <conditions>
                            <condition number="36" type="jump" coverage="100%" />
                          </conditions>
                        </line>
                        <line number="17" hits="1" branch="False" />
                        <line number="18" hits="1" branch="False" />
                      </lines>
                    </method>
                  </methods>
                  <lines>
                    <line number="15" hits="1" branch="False" />
                    <line number="16" hits="1" branch="True" condition-coverage="100% (2/2)">
                      <conditions>
                        <condition number="36" type="jump" coverage="100%" />
                      </conditions>
                    </line>
                    <line number="17" hits="1" branch="False" />
                    <line number="18" hits="1" branch="False" />
                  </lines>
                </class>
                <class name="Shop.Calc/&lt;Upto&gt;d__3" filename="Calc.cs" line-rate="1" branch-rate="1" complexity="2">
                  <methods>
                    <method name="MoveNext" signature="()" line-rate="1" branch-rate="1" complexity="2">
                      <lines>
                        <line number="21" hits="1" branch="False" />
                        <line number="22" hits="6" branch="True" condition-coverage="100% (2/2)">
                          <conditions>
                            <condition number="101" type="jump" coverage="100%" />
                          </conditions>
                        </line>
                        <line number="23" hits="2" branch="False" />
                        <line number="24" hits="1" branch="False" />
                      </lines>
                    </method>
                  </methods>
                  <lines>
                    <line number="21" hits="1" branch="False" />
                    <line number="22" hits="6" branch="True" condition-coverage="100% (2/2)">
                      <conditions>
                        <condition number="101" type="jump" coverage="100%" />
                      </conditions>
                    </line>
                    <line number="23" hits="2" branch="False" />
                    <line number="24" hits="1" branch="False" />
                  </lines>
                </class>
                <class name="Shop.Box`1" filename="Calc.cs" line-rate="1" branch-rate="1" complexity="4">
                  <methods>
                    <method name="Get" signature="()" line-rate="1" branch-rate="1" complexity="1">
                      <lines>
                        <line number="36" hits="1" branch="False" />
                      </lines>
                    </method>
                    <method name="Apply" signature="(System.Int32)" line-rate="1" branch-rate="1" complexity="2">
                      <lines>
                        <line number="37" hits="2" branch="True" condition-coverage="100% (2/2)">
                          <conditions>
                            <condition number="16" type="jump" coverage="100%" />
                          </conditions>
                        </line>
                      </lines>
                    </method>
                    <method name=".ctor" signature="(T)" line-rate="1" branch-rate="1" complexity="1">
                      <lines>
                        <line number="34" hits="2" branch="False" />
                      </lines>
                    </method>
                  </methods>
                  <lines>
                    <line number="36" hits="1" branch="False" />
                    <line number="37" hits="2" branch="True" condition-coverage="100% (2/2)">
                      <conditions>
                        <condition number="16" type="jump" coverage="100%" />
                      </conditions>
                    </line>
                    <line number="34" hits="2" branch="False" />
                  </lines>
                </class>
                <class name="Shop.Calc" filename="Calc.More.cs" line-rate="1" branch-rate="1" complexity="2">
                  <methods>
                    <method name="Neg" signature="(System.Int32)" line-rate="1" branch-rate="1" complexity="1">
                      <lines>
                        <line number="6" hits="1" branch="False" />
                        <line number="8" hits="1" branch="False" />
                        <line number="9" hits="1" branch="False" />
                      </lines>
                    </method>
                    <method name="&lt;Neg&gt;g__Local|6_0" signature="(System.Int32)" line-rate="1" branch-rate="1" complexity="1">
                      <lines>
                        <line number="7" hits="1" branch="False" />
                      </lines>
                    </method>
                  </methods>
                  <lines>
                    <line number="6" hits="1" branch="False" />
                    <line number="8" hits="1" branch="False" />
                    <line number="9" hits="1" branch="False" />
                    <line number="7" hits="1" branch="False" />
                  </lines>
                </class>
              </classes>
            </package>
          </packages>
        </coverage>
        """;

    public const string Microsoft = """
        <?xml version="1.0" encoding="utf-8" standalone="yes"?>
        <coverage line-rate="0.9375" branch-rate="0.7" complexity="26" version="1.9" timestamp="1797488644" lines-covered="30" lines-valid="32" branches-covered="7" branches-valid="10">
          <packages>
            <package line-rate="1" branch-rate="1" complexity="9" name="Lib.Tests">
              <classes>
                <class line-rate="1" branch-rate="1" complexity="7" name="CalcTests" filename="C:\src\Shop\Lib.Tests\CalcTests.cs">
                  <methods>
                    <method line-rate="1" branch-rate="1" complexity="1" name="Adds" signature="()">
                      <lines>
                        <line number="5" hits="1" branch="False" />
                      </lines>
                    </method>
                    <method line-rate="1" branch-rate="1" complexity="1" name="Signs" signature="()">
                      <lines>
                        <line number="6" hits="1" branch="False" />
                      </lines>
                    </method>
                    <method line-rate="1" branch-rate="1" complexity="1" name="Upto" signature="()">
                      <lines>
                        <line number="8" hits="1" branch="False" />
                      </lines>
                    </method>
                    <method line-rate="1" branch-rate="1" complexity="2" name="Inner" signature="()">
                      <lines>
                        <line number="9" hits="1" branch="True" condition-coverage="100% (2/2)">
                          <conditions>
                            <condition number="0" type="jump" coverage="100%" />
                          </conditions>
                        </line>
                      </lines>
                    </method>
                    <method line-rate="1" branch-rate="1" complexity="1" name="Boxes" signature="()">
                      <lines>
                        <line number="10" hits="1" branch="False" />
                      </lines>
                    </method>
                    <method line-rate="1" branch-rate="1" complexity="1" name="Negates" signature="()">
                      <lines>
                        <line number="11" hits="1" branch="False" />
                      </lines>
                    </method>
                  </methods>
                  <lines>
                    <line number="5" hits="1" branch="False" />
                    <line number="6" hits="1" branch="False" />
                    <line number="8" hits="1" branch="False" />
                    <line number="9" hits="1" branch="True" condition-coverage="100% (2/2)">
                      <conditions>
                        <condition number="0" type="jump" coverage="100%" />
                      </conditions>
                    </line>
                    <line number="10" hits="1" branch="False" />
                    <line number="11" hits="1" branch="False" />
                  </lines>
                </class>
                <class line-rate="1" branch-rate="1" complexity="1" name="CalcTests.&lt;&gt;c" filename="C:\src\Shop\Lib.Tests\CalcTests.cs">
                  <methods>
                    <method line-rate="1" branch-rate="1" complexity="1" name="&lt;Inner&gt;b__4_0" signature="(int)">
                      <lines>
                        <line number="9" hits="1" branch="False" />
                      </lines>
                    </method>
                  </methods>
                  <lines>
                    <line number="9" hits="1" branch="False" />
                  </lines>
                </class>
                <class line-rate="1" branch-rate="1" complexity="1" name="CalcTests.&lt;Twice&gt;d__2" filename="C:\src\Shop\Lib.Tests\CalcTests.cs">
                  <methods>
                    <method line-rate="1" branch-rate="1" complexity="1" name="MoveNext" signature="()">
                      <lines>
                        <line number="7" hits="1" branch="False" />
                      </lines>
                    </method>
                  </methods>
                  <lines>
                    <line number="7" hits="1" branch="False" />
                  </lines>
                </class>
              </classes>
            </package>
            <package line-rate="0.9166666666666666" branch-rate="0.625" complexity="17" name="Lib">
              <classes>
                <class line-rate="0.7142857142857143" branch-rate="0.25" complexity="6" name="Shop.Calc" filename="C:\src\Shop\Lib\Calc.cs">
                  <methods>
                    <method line-rate="1" branch-rate="1" complexity="1" name="Add" signature="(int, int)">
                      <lines>
                        <line number="5" hits="1" branch="False" />
                      </lines>
                    </method>
                    <method line-rate="0.8" branch-rate="0.25" complexity="4" name="Sign" signature="(int)">
                      <lines>
                        <line number="8" hits="1" branch="False" />
                        <line number="9" hits="1" branch="True" condition-coverage="50% (1/2)">
                          <conditions>
                            <condition number="0" type="jump" coverage="50%" />
                          </conditions>
                        </line>
                        <line number="10" hits="1" branch="False" />
                        <line number="11" hits="0" branch="True" condition-coverage="0% (0/2)">
                          <conditions>
                            <condition number="0" type="jump" coverage="0%" />
                          </conditions>
                        </line>
                        <line number="12" hits="1" branch="False" />
                      </lines>
                    </method>
                    <method line-rate="0" branch-rate="1" complexity="1" name="Never" signature="()">
                      <lines>
                        <line number="26" hits="0" branch="False" />
                      </lines>
                    </method>
                  </methods>
                  <lines>
                    <line number="5" hits="1" branch="False" />
                    <line number="8" hits="1" branch="False" />
                    <line number="9" hits="1" branch="True" condition-coverage="50% (1/2)">
                      <conditions>
                        <condition number="0" type="jump" coverage="50%" />
                      </conditions>
                    </line>
                    <line number="10" hits="1" branch="False" />
                    <line number="11" hits="0" branch="True" condition-coverage="0% (0/2)">
                      <conditions>
                        <condition number="0" type="jump" coverage="0%" />
                      </conditions>
                    </line>
                    <line number="12" hits="1" branch="False" />
                    <line number="26" hits="0" branch="False" />
                  </lines>
                </class>
                <class line-rate="1" branch-rate="1" complexity="2" name="Shop.Calc" filename="C:\src\Shop\Lib\Calc.More.cs">
                  <methods>
                    <method line-rate="1" branch-rate="1" complexity="1" name="Neg" signature="(int)">
                      <lines>
                        <line number="6" hits="1" branch="False" />
                        <line number="8" hits="1" branch="False" />
                        <line number="9" hits="1" branch="False" />
                      </lines>
                    </method>
                    <method line-rate="1" branch-rate="1" complexity="1" name="&lt;Neg&gt;g__Local|6_0" signature="(int)">
                      <lines>
                        <line number="7" hits="1" branch="False" />
                      </lines>
                    </method>
                  </methods>
                  <lines>
                    <line number="6" hits="1" branch="False" />
                    <line number="7" hits="1" branch="False" />
                    <line number="8" hits="1" branch="False" />
                    <line number="9" hits="1" branch="False" />
                  </lines>
                </class>
                <class line-rate="1" branch-rate="1" complexity="4" name="Shop.Box&lt;T&gt;" filename="C:\src\Shop\Lib\Calc.cs">
                  <methods>
                    <method line-rate="1" branch-rate="1" complexity="1" name=".ctor" signature="(T)">
                      <lines>
                        <line number="34" hits="1" branch="False" />
                      </lines>
                    </method>
                    <method line-rate="1" branch-rate="1" complexity="1" name="Get" signature="()">
                      <lines>
                        <line number="36" hits="1" branch="False" />
                      </lines>
                    </method>
                    <method line-rate="1" branch-rate="1" complexity="2" name="Apply" signature="(int)">
                      <lines>
                        <line number="37" hits="1" branch="True" condition-coverage="100% (2/2)">
                          <conditions>
                            <condition number="0" type="jump" coverage="100%" />
                          </conditions>
                        </line>
                      </lines>
                    </method>
                  </methods>
                  <lines>
                    <line number="34" hits="1" branch="False" />
                    <line number="36" hits="1" branch="False" />
                    <line number="37" hits="1" branch="True" condition-coverage="100% (2/2)">
                      <conditions>
                        <condition number="0" type="jump" coverage="100%" />
                      </conditions>
                    </line>
                  </lines>
                </class>
                <class line-rate="1" branch-rate="1" complexity="1" name="Shop.Calc.Inner" filename="C:\src\Shop\Lib\Calc.cs">
                  <methods>
                    <method line-rate="1" branch-rate="1" complexity="1" name="Value" signature="(System.Func&lt;int, int&gt;)">
                      <lines>
                        <line number="30" hits="1" branch="False" />
                      </lines>
                    </method>
                  </methods>
                  <lines>
                    <line number="30" hits="1" branch="False" />
                  </lines>
                </class>
                <class line-rate="1" branch-rate="1" complexity="1" name="Shop.Calc.&lt;TwiceAsync&gt;d__2" filename="C:\src\Shop\Lib\Calc.cs">
                  <methods>
                    <method line-rate="1" branch-rate="1" complexity="1" name="MoveNext" signature="()">
                      <lines>
                        <line number="15" hits="1" branch="False" />
                        <line number="16" hits="1" branch="False" />
                        <line number="17" hits="1" branch="False" />
                        <line number="18" hits="1" branch="False" />
                      </lines>
                    </method>
                  </methods>
                  <lines>
                    <line number="15" hits="1" branch="False" />
                    <line number="16" hits="1" branch="False" />
                    <line number="17" hits="1" branch="False" />
                    <line number="18" hits="1" branch="False" />
                  </lines>
                </class>
                <class line-rate="1" branch-rate="1" complexity="2" name="Shop.Calc.&lt;Upto&gt;d__3" filename="C:\src\Shop\Lib\Calc.cs">
                  <methods>
                    <method line-rate="1" branch-rate="1" complexity="2" name="MoveNext" signature="()">
                      <lines>
                        <line number="21" hits="1" branch="False" />
                        <line number="22" hits="1" branch="True" condition-coverage="100% (2/2)">
                          <conditions>
                            <condition number="0" type="jump" coverage="100%" />
                          </conditions>
                        </line>
                        <line number="23" hits="1" branch="False" />
                        <line number="24" hits="1" branch="False" />
                      </lines>
                    </method>
                  </methods>
                  <lines>
                    <line number="21" hits="1" branch="False" />
                    <line number="22" hits="1" branch="True" condition-coverage="100% (2/2)">
                      <conditions>
                        <condition number="0" type="jump" coverage="100%" />
                      </conditions>
                    </line>
                    <line number="23" hits="1" branch="False" />
                    <line number="24" hits="1" branch="False" />
                  </lines>
                </class>
                <class line-rate="1" branch-rate="1" complexity="1" name="Shop.Box.&lt;&gt;c&lt;T&gt;" filename="C:\src\Shop\Lib\Calc.cs">
                  <methods>
                    <method line-rate="1" branch-rate="1" complexity="1" name="&lt;Apply&gt;b__3_0" signature="(int)">
                      <lines>
                        <line number="37" hits="1" branch="False" />
                      </lines>
                    </method>
                  </methods>
                  <lines>
                    <line number="37" hits="1" branch="False" />
                  </lines>
                </class>
              </classes>
            </package>
          </packages>
        </coverage>
        """;
}
