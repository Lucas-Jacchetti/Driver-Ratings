import { CfnOutput, Duration, RemovalPolicy, Stack, StackProps } from 'aws-cdk-lib';
import { HttpApi, HttpStage } from 'aws-cdk-lib/aws-apigatewayv2';
import { HttpLambdaIntegration } from 'aws-cdk-lib/aws-apigatewayv2-integrations';
import * as cloudfront from 'aws-cdk-lib/aws-cloudfront';
import { HttpOrigin, S3BucketOrigin } from 'aws-cdk-lib/aws-cloudfront-origins';
import { PolicyStatement } from 'aws-cdk-lib/aws-iam';
import { Architecture, Code, Function as LambdaFunction, Runtime } from 'aws-cdk-lib/aws-lambda';
import { LogGroup, RetentionDays } from 'aws-cdk-lib/aws-logs';
import { BlockPublicAccess, Bucket, BucketEncryption } from 'aws-cdk-lib/aws-s3';
import { BucketDeployment, CacheControl, Source } from 'aws-cdk-lib/aws-s3-deployment';
import { Construct } from 'constructs';
import { join } from 'node:path';

// Gerados por "npm run build", antes do deploy.
const API_PACKAGE = join(__dirname, '../.artifacts/api');
const FRONTEND_BUILD = join(__dirname, '../../frontend/dist/f1ratings-frontend/browser');

export interface AppStackProps extends StackProps {
  readonly ssmParameterPath: string;
  readonly cloudFrontOriginRanges: string[];
}

export class AppStack extends Stack {
  constructor(scope: Construct, id: string, props: AppStackProps) {
    super(scope, id, props);

    const api = this.createApi(props);
    const bucket = new Bucket(this, 'FrontendBucket', {
      // Só o CloudFront lê o bucket: acaba o site HTTP do S3.
      blockPublicAccess: BlockPublicAccess.BLOCK_ALL,
      encryption: BucketEncryption.S3_MANAGED,
      enforceSSL: true,
    });
    const distribution = this.createDistribution(bucket, api);
    this.deployFrontend(bucket, distribution);

    new CfnOutput(this, 'SiteUrl', { value: `https://${distribution.distributionDomainName}` });
    new CfnOutput(this, 'ApiUrl', { value: api.apiEndpoint });
  }

  private createApi(props: AppStackProps): HttpApi {
    const apiFunction = new LambdaFunction(this, 'ApiFunction', {
      runtime: Runtime.DOTNET_10,
      architecture: Architecture.ARM_64,
      handler: 'backend',
      code: Code.fromAsset(API_PACKAGE),
      // A CPU cresce junto com a memória: menos que isso deixa o início a frio bem mais lento.
      memorySize: 1024,
      // O API Gateway desiste em 30s.
      timeout: Duration.seconds(29),
      logGroup: new LogGroup(this, 'ApiLogs', {
        retention: RetentionDays.ONE_MONTH,
        removalPolicy: RemovalPolicy.DESTROY,
      }),
      environment: {
        ASPNETCORE_ENVIRONMENT: 'Production',
        // Só o caminho. Os valores ficam no SSM e nunca passam pelo CloudFormation.
        SSM_PARAMETER_PATH: props.ssmParameterPath,
        ForwardedHeaders__KnownNetworks: props.cloudFrontOriginRanges.join(','),
      },
    });

    apiFunction.addToRolePolicy(
      new PolicyStatement({
        actions: ['ssm:GetParametersByPath'],
        resources: ['', '/*'].map((suffix) =>
          this.formatArn({
            service: 'ssm',
            resource: 'parameter',
            resourceName: props.ssmParameterPath.replace(/^\//, '') + suffix,
          }),
        ),
      }),
    );

    const httpApi = new HttpApi(this, 'HttpApi', {
      createDefaultStage: false,
      defaultIntegration: new HttpLambdaIntegration('ApiIntegration', apiFunction),
    });

    new HttpStage(this, 'ApiStage', {
      httpApi,
      stageName: '$default',
      autoDeploy: true,
      // Teto para a API inteira. Segura abuso e, junto, a conta da AWS.
      throttle: { rateLimit: 50, burstLimit: 100 },
    });

    return httpApi;
  }

  private createDistribution(bucket: Bucket, api: HttpApi): cloudfront.Distribution {
    // Rotas do Angular (/races, /communities/...) não existem no bucket: entregam o index.html.
    // Feito aqui, e não com página de erro do CloudFront, para não trocar os 403/404 da API por HTML.
    const spaRouting = new cloudfront.Function(this, 'SpaRouting', {
      runtime: cloudfront.FunctionRuntime.JS_2_0,
      code: cloudfront.FunctionCode.fromInline(`
function handler(event) {
  var request = event.request;
  var lastSegment = request.uri.split('/').pop();
  if (!lastSegment.includes('.')) request.uri = '/index.html';
  return request;
}`),
    });

    const frontendHeaders = new cloudfront.ResponseHeadersPolicy(this, 'FrontendHeaders', {
      securityHeadersBehavior: {
        strictTransportSecurity: { accessControlMaxAge: Duration.days(365), override: true },
        contentTypeOptions: { override: true },
        frameOptions: { frameOption: cloudfront.HeadersFrameOption.DENY, override: true },
        // O login do Google precisa receber a origem da página.
        referrerPolicy: {
          referrerPolicy: cloudfront.HeadersReferrerPolicy.STRICT_ORIGIN_WHEN_CROSS_ORIGIN,
          override: true,
        },
      },
    });

    return new cloudfront.Distribution(this, 'Distribution', {
      defaultRootObject: 'index.html',
      defaultBehavior: {
        origin: S3BucketOrigin.withOriginAccessControl(bucket),
        viewerProtocolPolicy: cloudfront.ViewerProtocolPolicy.REDIRECT_TO_HTTPS,
        cachePolicy: cloudfront.CachePolicy.CACHING_OPTIMIZED,
        responseHeadersPolicy: frontendHeaders,
        functionAssociations: [
          { eventType: cloudfront.FunctionEventType.VIEWER_REQUEST, function: spaRouting },
        ],
      },
      additionalBehaviors: {
        '/api/*': {
          origin: new HttpOrigin(`${api.apiId}.execute-api.${this.region}.${this.urlSuffix}`),
          viewerProtocolPolicy: cloudfront.ViewerProtocolPolicy.HTTPS_ONLY,
          allowedMethods: cloudfront.AllowedMethods.ALLOW_ALL,
          cachePolicy: cloudfront.CachePolicy.CACHING_DISABLED,
          // O API Gateway recusa requisições com o Host do CloudFront.
          originRequestPolicy: cloudfront.OriginRequestPolicy.ALL_VIEWER_EXCEPT_HOST_HEADER,
        },
      },
    });
  }

  private deployFrontend(bucket: Bucket, distribution: cloudfront.Distribution): void {
    // prune: false mantém os bundles antigos: quem está com a aba aberta não quebra no deploy.
    const assets = new BucketDeployment(this, 'FrontendAssets', {
      destinationBucket: bucket,
      sources: [Source.asset(FRONTEND_BUILD, { exclude: ['index.html'] })],
      cacheControl: [CacheControl.fromString('public, max-age=86400')],
      prune: false,
    });

    // O index.html vai por último, quando os bundles que ele aponta já existem.
    const index = new BucketDeployment(this, 'FrontendIndex', {
      destinationBucket: bucket,
      sources: [Source.asset(FRONTEND_BUILD, { exclude: ['*', '!index.html'] })],
      cacheControl: [CacheControl.fromString('no-cache')],
      prune: false,
      distribution,
      distributionPaths: ['/*'],
    });
    index.node.addDependency(assets);
  }
}
