import { App } from 'aws-cdk-lib';
import { AppStack } from './lib/app-stack';
import { loadCloudFrontOriginRanges } from './lib/cloudfront-ranges';
import { GitHubDeployStack } from './lib/github-deploy-stack';

async function main(): Promise<void> {
  const app = new App();

  // A conta vem das credenciais em uso; a região fica fixa.
  const env = { account: process.env.CDK_DEFAULT_ACCOUNT, region: 'us-east-2' };

  new AppStack(app, 'DriverRatingsApp', {
    env,
    description: 'Driver Ratings: front (S3 + CloudFront) e API (API Gateway + Lambda)',
    ssmParameterPath: '/driver-ratings/prod',
    cloudFrontOriginRanges: await loadCloudFrontOriginRanges(),
  });

  new GitHubDeployStack(app, 'DriverRatingsGitHub', {
    env,
    description: 'Driver Ratings: permissao de deploy do GitHub Actions, sem chave fixa',
    repository: app.node.getContext('githubRepository'),
    // A conta só pode ter um provedor OIDC do GitHub. Se já existir: -c createGithubOidcProvider=false
    createOidcProvider: String(app.node.tryGetContext('createGithubOidcProvider')) !== 'false',
  });

  app.synth();
}

main().catch((error) => {
  console.error(error);
  process.exit(1);
});
