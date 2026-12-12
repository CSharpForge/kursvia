namespace Kursvia.Infrastructure.Tests.Scorm;

/// <summary>Manifests shaped like the ones authoring tools export.</summary>
internal static class Manifests
{
    public const string Scorm12 = """
        <?xml version="1.0" encoding="UTF-8"?>
        <manifest identifier="forklift" version="1.0"
                  xmlns="http://www.imsproject.org/xsd/imscp_rootv1p1p2"
                  xmlns:adlcp="http://www.adlnet.org/xsd/adlcp_rootv1p2">
          <metadata><schema>ADL SCORM</schema><schemaversion>1.2</schemaversion></metadata>
          <organizations default="org1">
            <organization identifier="org1">
              <title>Forklift basics</title>
              <item identifier="item1" identifierref="res1"><title>Forklift basics</title></item>
            </organization>
          </organizations>
          <resources>
            <resource identifier="res1" type="webcontent" adlcp:scormtype="sco" href="index_lms.html">
              <file href="index_lms.html"/>
              <file href="story_content/user.js"/>
            </resource>
          </resources>
        </manifest>
        """;

    public static string Scorm2004(string schemaVersion) => $"""
        <?xml version="1.0" encoding="UTF-8"?>
        <manifest identifier="onboarding" version="1"
                  xmlns="http://www.imsglobal.org/xsd/imscp_v1p1"
                  xmlns:adlcp="http://www.adlnet.org/xsd/adlcp_v1p3"
                  xmlns:adlseq="http://www.adlnet.org/xsd/adlseq_v1p3"
                  xmlns:imsss="http://www.imsglobal.org/xsd/imsss">
          <metadata><schema>ADL SCORM</schema><schemaversion>{schemaVersion}</schemaversion></metadata>
          <organizations default="ORG">
            <organization identifier="ORG">
              <title>Onboarding 2027</title>
              <item identifier="I1" identifierref="R1"><title>Welcome</title></item>
              <item identifier="I2" identifierref="R2"><title>Your first week</title></item>
            </organization>
          </organizations>
          <resources>
            <resource identifier="R1" type="webcontent" adlcp:scormType="sco" xml:base="lessons/" href="welcome.html?start=1">
              <file href="welcome.html"/>
            </resource>
            <resource identifier="R2" type="webcontent" adlcp:scormType="sco" href="lessons/week%20one.html">
              <file href="lessons/week one.html"/>
              <dependency identifierref="SHARED"/>
            </resource>
            <resource identifier="SHARED" type="webcontent" adlcp:scormType="asset">
              <file href="shared/style.css"/>
            </resource>
          </resources>
        </manifest>
        """;

    public static readonly string[] Scorm12Files = ["imsmanifest.xml", "index_lms.html", "story_content/user.js"];

    public static readonly string[] Scorm2004Files = ["imsmanifest.xml", "lessons/welcome.html", "lessons/week one.html", "shared/style.css"];
}
