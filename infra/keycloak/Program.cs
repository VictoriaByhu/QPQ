using Platform.Infrastructure;

// pulumi preview | pulumi up | pulumi stack output
return await Pulumi.Deployment.RunAsync<KeycloakStack>();
