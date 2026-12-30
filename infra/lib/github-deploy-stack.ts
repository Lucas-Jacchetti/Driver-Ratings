import { CfnOutput, Duration, Stack, StackProps } from 'aws-cdk-lib';
import { CfnOIDCProvider, PolicyStatement, Role, WebIdentityPrincipal } from 'aws-cdk-lib/aws-iam';
import { Construct } from 'constructs';

const ISSUER = 'token.actions.githubusercontent.com';

export interface GitHubDeployStackProps extends StackProps {
  /** dono/repositorio */
  readonly repository: string;
  readonly createOidcProvider: boolean;
}

/**
 * Deixa o GitHub Actions publicar com credencial temporária, no lugar da chave AWS fixa.
 * Só vale para a branch main deste repositório.
 */
export class GitHubDeployStack extends Stack {
  constructor(scope: Construct, id: string, props: GitHubDeployStackProps) {
    super(scope, id, props);

    const providerArn = props.createOidcProvider
      ? new CfnOIDCProvider(this, 'GitHubOidc', {
          url: `https://${ISSUER}`,
          clientIdList: ['sts.amazonaws.com'],
        }).attrArn
      : `arn:${this.partition}:iam::${this.account}:oidc-provider/${ISSUER}`;

    const role = new Role(this, 'DeployRole', {
      roleName: 'driver-ratings-github-deploy',
      maxSessionDuration: Duration.hours(1),
      assumedBy: new WebIdentityPrincipal(providerArn, {
        StringEquals: {
          [`${ISSUER}:aud`]: 'sts.amazonaws.com',
          [`${ISSUER}:sub`]: `repo:${props.repository}:ref:refs/heads/main`,
        },
      }),
    });

    // A role só assume as roles que o "cdk bootstrap" criou; são elas que fazem o deploy.
    role.addToPrincipalPolicy(
      new PolicyStatement({
        actions: ['sts:AssumeRole'],
        resources: [`arn:${this.partition}:iam::${this.account}:role/cdk-hnb659fds-*-${this.account}-${this.region}`],
      }),
    );

    new CfnOutput(this, 'DeployRoleArn', { value: role.roleArn });
  }
}
