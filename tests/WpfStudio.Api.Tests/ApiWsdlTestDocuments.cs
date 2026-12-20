namespace WpfStudio.Api.Tests;

/// <summary>Small WSDLs and schemas written for these tests: a calculator, an orders service with complex types, and an rpc weather service.</summary>
internal static class ApiWsdlTestDocuments
{
    public const string CalculatorNamespace = "http://example.com/calculator";

    /// <summary>Document/literal, with a SOAP 1.1 port at <paramref name="address"/> and a SOAP 1.2 port below it.</summary>
    public static string Calculator(string address = "http://calc.example.com/Calculator.svc") => $$"""
        <?xml version="1.0" encoding="utf-8"?>
        <wsdl:definitions name="CalculatorService" targetNamespace="http://example.com/calculator"
            xmlns:wsdl="http://schemas.xmlsoap.org/wsdl/" xmlns:soap="http://schemas.xmlsoap.org/wsdl/soap/"
            xmlns:soap12="http://schemas.xmlsoap.org/wsdl/soap12/" xmlns:xs="http://www.w3.org/2001/XMLSchema"
            xmlns:calc="http://example.com/calculator">
          <wsdl:documentation>Adds and divides numbers.</wsdl:documentation>
          <wsdl:types>
            <xs:schema targetNamespace="http://example.com/calculator" elementFormDefault="qualified">
              <xs:element name="Add">
                <xs:complexType>
                  <xs:sequence>
                    <xs:element name="a" type="xs:int"/>
                    <xs:element name="b" type="xs:int"/>
                  </xs:sequence>
                </xs:complexType>
              </xs:element>
              <xs:element name="AddResponse">
                <xs:complexType><xs:sequence><xs:element name="result" type="xs:int"/></xs:sequence></xs:complexType>
              </xs:element>
              <xs:element name="Divide">
                <xs:complexType>
                  <xs:sequence>
                    <xs:element name="dividend" type="xs:double"/>
                    <xs:element name="divisor" type="xs:double"/>
                    <xs:element name="rounding" type="calc:Rounding" minOccurs="0"/>
                  </xs:sequence>
                </xs:complexType>
              </xs:element>
              <xs:element name="DivideResponse">
                <xs:complexType><xs:sequence><xs:element name="result" type="xs:double"/></xs:sequence></xs:complexType>
              </xs:element>
              <xs:simpleType name="Rounding">
                <xs:restriction base="xs:string">
                  <xs:enumeration value="Down"/>
                  <xs:enumeration value="Up"/>
                </xs:restriction>
              </xs:simpleType>
            </xs:schema>
          </wsdl:types>
          <wsdl:message name="AddIn"><wsdl:part name="parameters" element="calc:Add"/></wsdl:message>
          <wsdl:message name="AddOut"><wsdl:part name="parameters" element="calc:AddResponse"/></wsdl:message>
          <wsdl:message name="DivideIn"><wsdl:part name="parameters" element="calc:Divide"/></wsdl:message>
          <wsdl:message name="DivideOut"><wsdl:part name="parameters" element="calc:DivideResponse"/></wsdl:message>
          <wsdl:portType name="ICalculator">
            <wsdl:operation name="Add">
              <wsdl:documentation>
                Adds two whole numbers.
                Overflow wraps around.
              </wsdl:documentation>
              <wsdl:input message="calc:AddIn"/>
              <wsdl:output message="calc:AddOut"/>
            </wsdl:operation>
            <wsdl:operation name="Divide">
              <wsdl:input message="calc:DivideIn"/>
              <wsdl:output message="calc:DivideOut"/>
            </wsdl:operation>
          </wsdl:portType>
          <wsdl:binding name="CalculatorSoap" type="calc:ICalculator">
            <soap:binding transport="http://schemas.xmlsoap.org/soap/http" style="document"/>
            <wsdl:operation name="Add">
              <soap:operation soapAction="http://example.com/calculator/Add" style="document"/>
              <wsdl:input><soap:body use="literal"/></wsdl:input>
              <wsdl:output><soap:body use="literal"/></wsdl:output>
            </wsdl:operation>
            <wsdl:operation name="Divide">
              <soap:operation soapAction="http://example.com/calculator/Divide"/>
              <wsdl:input><soap:body use="literal"/></wsdl:input>
              <wsdl:output><soap:body use="literal"/></wsdl:output>
            </wsdl:operation>
          </wsdl:binding>
          <wsdl:binding name="CalculatorSoap12" type="calc:ICalculator">
            <soap12:binding transport="http://schemas.xmlsoap.org/soap/http"/>
            <wsdl:operation name="Add">
              <soap12:operation soapAction="http://example.com/calculator/Add"/>
              <wsdl:input><soap12:body use="literal"/></wsdl:input>
              <wsdl:output><soap12:body use="literal"/></wsdl:output>
            </wsdl:operation>
            <wsdl:operation name="Divide">
              <soap12:operation soapAction="http://example.com/calculator/Divide"/>
              <wsdl:input><soap12:body use="literal"/></wsdl:input>
              <wsdl:output><soap12:body use="literal"/></wsdl:output>
            </wsdl:operation>
          </wsdl:binding>
          <wsdl:service name="Calculator">
            <wsdl:documentation>Arithmetic as a service.</wsdl:documentation>
            <wsdl:port name="CalculatorSoap" binding="calc:CalculatorSoap"><soap:address location="{{address}}"/></wsdl:port>
            <wsdl:port name="CalculatorSoap12" binding="calc:CalculatorSoap12"><soap12:address location="{{address}}/soap12"/></wsdl:port>
          </wsdl:service>
        </wsdl:definitions>
        """;

    /// <summary>An orders service whose WSDL, in the default namespace, imports its types from <c>schemas/order-types.xsd</c>, which includes <c>common.xsd</c>.</summary>
    public static string Orders(string typesLocation = "schemas/order-types.xsd", string extraImports = "") => $$"""
        <definitions name="Orders" targetNamespace="urn:example:orders" xmlns="http://schemas.xmlsoap.org/wsdl/"
            xmlns:soap="http://schemas.xmlsoap.org/wsdl/soap/" xmlns:xs="http://www.w3.org/2001/XMLSchema"
            xmlns:tns="urn:example:orders" xmlns:ord="urn:example:orders:types">
          <types>
            <xs:schema targetNamespace="urn:example:orders">
              <xs:import namespace="urn:example:orders:types" schemaLocation="{{typesLocation}}"/>
              {{extraImports}}
            </xs:schema>
          </types>
          <message name="PlaceOrderRequest"><part name="body" element="ord:PlaceOrder"/></message>
          <message name="SignIn"><part name="who" element="ord:Caller"/></message>
          <portType name="OrdersPort">
            <operation name="PlaceOrder">
              <documentation>Places an order.</documentation>
              <input message="tns:PlaceOrderRequest"/>
            </operation>
          </portType>
          <binding name="OrdersBinding" type="tns:OrdersPort">
            <soap:binding style="document" transport="http://schemas.xmlsoap.org/soap/http"/>
            <operation name="PlaceOrder">
              <soap:operation soapAction="urn:example:orders#PlaceOrder"/>
              <input>
                <soap:header message="tns:SignIn" part="who" use="literal"/>
                <soap:body use="literal"/>
              </input>
            </operation>
          </binding>
          <service name="OrderService">
            <port name="OrdersPort" binding="tns:OrdersBinding"><soap:address location="https://orders.example.com/soap"/></port>
          </service>
        </definitions>
        """;

    public const string OrderTypes = """
        <?xml version="1.0" encoding="utf-8"?>
        <xs:schema targetNamespace="urn:example:orders:types" elementFormDefault="qualified"
            xmlns:xs="http://www.w3.org/2001/XMLSchema" xmlns:ord="urn:example:orders:types">
          <xs:include schemaLocation="common.xsd"/>
          <xs:element name="Caller">
            <xs:complexType>
              <xs:sequence>
                <xs:element name="user" type="xs:string"/>
                <xs:element name="tenant" type="xs:string"/>
              </xs:sequence>
            </xs:complexType>
          </xs:element>
          <xs:element name="PlaceOrder">
            <xs:complexType>
              <xs:sequence>
                <xs:element name="customer" type="xs:string"/>
                <xs:element name="line" type="ord:OrderLine" maxOccurs="unbounded"/>
                <xs:element name="note" type="xs:string" minOccurs="0"/>
                <xs:choice>
                  <xs:element name="email" type="xs:string"/>
                  <xs:element name="phone" type="xs:string"/>
                  <xs:element name="fax" type="xs:string"/>
                </xs:choice>
                <xs:element name="status" type="ord:Status"/>
                <xs:element name="category" type="ord:Category"/>
                <xs:element name="shipTo" type="ord:Address"/>
                <xs:element name="placed" type="xs:dateTime"/>
                <xs:element name="deliverOn" type="xs:date"/>
                <xs:element name="express" type="xs:boolean"/>
                <xs:element name="total" type="ord:TaxedMoney"/>
              </xs:sequence>
              <xs:attribute name="version" type="xs:int" use="required"/>
              <xs:attribute name="channel" type="xs:string"/>
            </xs:complexType>
          </xs:element>
          <xs:complexType name="OrderLine">
            <xs:sequence>
              <xs:element name="sku" type="xs:string"/>
              <xs:element name="quantity" type="xs:positiveInteger"/>
              <xs:element name="price" type="ord:Money"/>
            </xs:sequence>
          </xs:complexType>
          <xs:complexType name="Money">
            <xs:simpleContent>
              <xs:extension base="xs:decimal">
                <xs:attribute name="currency" type="xs:string" use="required"/>
              </xs:extension>
            </xs:simpleContent>
          </xs:complexType>
          <xs:complexType name="TaxedMoney">
            <xs:simpleContent>
              <xs:extension base="ord:Money">
                <xs:attribute name="rate" type="xs:decimal" use="required"/>
              </xs:extension>
            </xs:simpleContent>
          </xs:complexType>
          <xs:simpleType name="Status">
            <xs:restriction base="xs:string">
              <xs:enumeration value="Draft"/>
              <xs:enumeration value="Placed"/>
            </xs:restriction>
          </xs:simpleType>
          <xs:complexType name="Category">
            <xs:sequence>
              <xs:element name="name" type="xs:string"/>
              <xs:element name="parent" type="ord:Category" minOccurs="0"/>
            </xs:sequence>
          </xs:complexType>
        </xs:schema>
        """;

    /// <summary>Included into the order types without a namespace of its own, so its names take theirs.</summary>
    public const string Common = """
        <xs:schema xmlns:xs="http://www.w3.org/2001/XMLSchema" elementFormDefault="qualified">
          <xs:complexType name="Address">
            <xs:sequence>
              <xs:element name="street" type="xs:string"/>
              <xs:element name="city" type="xs:string"/>
              <xs:element name="country" type="CountryCode"/>
            </xs:sequence>
          </xs:complexType>
          <xs:simpleType name="CountryCode">
            <xs:restriction base="xs:string">
              <xs:enumeration value="NL"/>
              <xs:enumeration value="BE"/>
            </xs:restriction>
          </xs:simpleType>
        </xs:schema>
        """;

    /// <summary>rpc style: Forecast is rpc/literal with parts by type, Legacy is rpc/encoded.</summary>
    public const string Weather = """
        <definitions name="Weather" targetNamespace="urn:example:weather" xmlns="http://schemas.xmlsoap.org/wsdl/"
            xmlns:soap="http://schemas.xmlsoap.org/wsdl/soap/" xmlns:xsd="http://www.w3.org/2001/XMLSchema" xmlns:tns="urn:example:weather">
          <message name="ForecastIn">
            <part name="city" type="xsd:string"/>
            <part name="days" type="xsd:int"/>
          </message>
          <portType name="WeatherPort">
            <operation name="Forecast"><input message="tns:ForecastIn"/></operation>
            <operation name="Legacy"><input message="tns:ForecastIn"/></operation>
          </portType>
          <binding name="WeatherBinding" type="tns:WeatherPort">
            <soap:binding style="rpc" transport="http://schemas.xmlsoap.org/soap/http"/>
            <operation name="Forecast">
              <soap:operation soapAction=""/>
              <input><soap:body use="literal" namespace="urn:example:weather:rpc"/></input>
            </operation>
            <operation name="Legacy">
              <soap:operation soapAction="urn:example:weather#Legacy"/>
              <input><soap:body use="encoded" namespace="urn:example:weather" encodingStyle="http://schemas.xmlsoap.org/soap/encoding/"/></input>
            </operation>
          </binding>
          <service name="Weather">
            <port name="WeatherPort" binding="tns:WeatherBinding"><soap:address location="http://weather.example.com/rpc"/></port>
          </service>
        </definitions>
        """;

    /// <summary>
    /// An element and its type share a name, as WCF writes them, and a node refers to itself by element: the type must
    /// expand, and the node must stop at its second appearance.
    /// </summary>
    public const string Tree = """
        <definitions name="Tree" targetNamespace="urn:example:tree" xmlns="http://schemas.xmlsoap.org/wsdl/"
            xmlns:soap="http://schemas.xmlsoap.org/wsdl/soap/" xmlns:xs="http://www.w3.org/2001/XMLSchema" xmlns:tree="urn:example:tree">
          <types>
            <xs:schema targetNamespace="urn:example:tree" elementFormDefault="qualified">
              <xs:element name="Save" type="tree:Save"/>
              <xs:complexType name="Save"><xs:sequence><xs:element ref="tree:Node"/></xs:sequence></xs:complexType>
              <xs:element name="Node">
                <xs:complexType>
                  <xs:sequence>
                    <xs:element name="label" type="xs:string"/>
                    <xs:element ref="tree:Node" minOccurs="0" maxOccurs="unbounded"/>
                  </xs:sequence>
                </xs:complexType>
              </xs:element>
            </xs:schema>
          </types>
          <message name="SaveIn"><part name="parameters" element="tree:Save"/></message>
          <portType name="TreePort"><operation name="Save"><input message="tree:SaveIn"/></operation></portType>
          <binding name="TreeBinding" type="tree:TreePort">
            <soap:binding style="document" transport="http://schemas.xmlsoap.org/soap/http"/>
            <operation name="Save"><soap:operation soapAction="urn:example:tree#Save"/><input><soap:body use="literal"/></input></operation>
          </binding>
          <service name="Tree"><port name="TreePort" binding="tree:TreeBinding"><soap:address location="http://tree.example.com/soap"/></port></service>
        </definitions>
        """;

    /// <summary>A folder with a space in its name holding the orders WSDL and its two schemas; deleted on dispose.</summary>
    public sealed class OrdersFolder : IDisposable
    {
        public OrdersFolder(string? wsdl = null)
        {
            Root = Path.Combine(Path.GetTempPath(), "WpfStudio ApiWsdl " + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Path.Combine(Root, "schemas"));
            WsdlPath = Path.Combine(Root, "orders.wsdl");
            File.WriteAllText(WsdlPath, wsdl ?? Orders());
            File.WriteAllText(Path.Combine(Root, "schemas", "order-types.xsd"), OrderTypes);
            File.WriteAllText(Path.Combine(Root, "schemas", "common.xsd"), Common);
        }

        public string Root { get; }
        public string WsdlPath { get; }
        public string Text => File.ReadAllText(WsdlPath);

        public void Dispose()
        {
            try
            {
                Directory.Delete(Root, recursive: true);
            }
            catch (IOException) { }
        }
    }
}
