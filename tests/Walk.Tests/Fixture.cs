namespace Walk.Tests;

internal static class Fixture
{
    public static string Read(string fileName) =>
        File.ReadAllText(Path.Combine(TestContext.CurrentContext.TestDirectory, "Fixtures", fileName));

    /// <summary>A minimal POU file with the given methods, each written as Name, Id, FolderPath and body.</summary>
    public static string Pou(params (string Name, string Id, string FolderPath, string Body)[] methods)
    {
        var methodXml = string.Concat(methods.Select(method => $"""
                <Method Name="{method.Name}" Id="{method.Id}" FolderPath="{method.FolderPath}">
                  <Declaration><![CDATA[METHOD {method.Name} : BOOL
            ]]></Declaration>
                  <Implementation>
                    <ST><![CDATA[{method.Body}]]></ST>
                  </Implementation>
                </Method>

            """));

        return $"""
            <?xml version="1.0" encoding="utf-8"?>
            <TcPlcObject Version="1.1.0.1">
              <POU Name="FB_Test" Id="{"{"}00000000-0000-0000-0000-000000000001{"}"}" SpecialFunc="None">
                <Declaration><![CDATA[FUNCTION_BLOCK FB_Test
            ]]></Declaration>
                <Implementation>
                  <ST><![CDATA[]]></ST>
                </Implementation>
            {methodXml}  </POU>
            </TcPlcObject>
            """;
    }
}
